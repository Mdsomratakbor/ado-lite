using System;
using System.Threading;
using System.Threading.Tasks;
using AdoLite.Core.Base;

namespace AdoLite.Core.Services
{
    /// <summary>
    /// Handles retries and circuit breaker logic for database operations.
    /// </summary>
    public class ResiliencyPolicy
    {
        private readonly ResiliencyOptions _options;
        private readonly Func<Exception, bool> _isTransient;
        private readonly Random _random = new();
        private int _consecutiveFailures;
        private DateTime? _circuitOpenedUtc;
        private readonly object _sync = new();

        public ResiliencyPolicy(ResiliencyOptions options, Func<Exception, bool> isTransient)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _isTransient = isTransient ?? throw new ArgumentNullException(nameof(isTransient));
        }

        public T Execute<T>(Func<T> action, bool isWrite, CancellationToken cancellationToken = default)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (!_options.Enabled) return action();

            int attempt = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsCircuitOpen(out var remaining))
                    throw new CircuitBreakerOpenException(remaining ?? _options.CircuitBreakerDuration);

                try
                {
                    var result = action();
                    ResetFailures();
                    return result;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    attempt++;
                    var shouldRetry = ShouldRetry(ex, isWrite, attempt);
                    RegisterFailure(ex, shouldRetry);

                    if (!shouldRetry)
                        throw;

                    var delay = ComputeDelay(attempt);
                    if (delay > TimeSpan.Zero)
                        Task.Delay(delay, cancellationToken).GetAwaiter().GetResult();
                }
            }
        }

        public async Task<T> ExecuteAsync<T>(Func<Task<T>> action, bool isWrite, CancellationToken cancellationToken = default)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (!_options.Enabled) return await action().ConfigureAwait(false);

            int attempt = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsCircuitOpen(out var remaining))
                    throw new CircuitBreakerOpenException(remaining ?? _options.CircuitBreakerDuration);

                try
                {
                    var result = await action().ConfigureAwait(false);
                    ResetFailures();
                    return result;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    attempt++;
                    var shouldRetry = ShouldRetry(ex, isWrite, attempt);
                    RegisterFailure(ex, shouldRetry);

                    if (!shouldRetry)
                        throw;

                    var delay = ComputeDelay(attempt);
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private bool ShouldRetry(Exception ex, bool isWrite, int attempt)
        {
            if (attempt > _options.MaxRetries) return false;
            if (isWrite && !_options.RetryWrites) return false;
            if (!_isTransient(ex)) return false;
            return true;
        }

        private void ResetFailures()
        {
            _consecutiveFailures = 0;
        }

        private void RegisterFailure(Exception ex, bool isRetryable)
        {
            var failures = Interlocked.Increment(ref _consecutiveFailures);
            if (!isRetryable || !_options.EnableCircuitBreaker) return;
            if (_options.CircuitBreakerFailureThreshold <= 0) return;

            if (failures >= _options.CircuitBreakerFailureThreshold)
            {
                lock (_sync)
                {
                    if (!_circuitOpenedUtc.HasValue)
                        _circuitOpenedUtc = DateTime.UtcNow;
                }
            }
        }

        private bool IsCircuitOpen(out TimeSpan? remaining)
        {
            remaining = null;
            if (!_options.EnableCircuitBreaker || !_circuitOpenedUtc.HasValue)
                return false;

            var opened = _circuitOpenedUtc.Value;
            var elapsed = DateTime.UtcNow - opened;
            if (elapsed < _options.CircuitBreakerDuration)
            {
                remaining = _options.CircuitBreakerDuration - elapsed;
                return true;
            }

            lock (_sync)
            {
                if (_circuitOpenedUtc == opened)
                {
                    _circuitOpenedUtc = null;
                    _consecutiveFailures = 0;
                }
            }
            return false;
        }

        private TimeSpan ComputeDelay(int attempt)
        {
            var factor = Math.Pow(_options.BackoffFactor, Math.Max(0, attempt - 1));
            var delayMs = _options.InitialDelay.TotalMilliseconds * factor;

            if (_options.MaxDelay.HasValue)
                delayMs = Math.Min(delayMs, _options.MaxDelay.Value.TotalMilliseconds);

            if (_options.JitterFactor > 0)
            {
                var jitter = delayMs * _options.JitterFactor * _random.NextDouble();
                delayMs += jitter;
            }

            return TimeSpan.FromMilliseconds(delayMs);
        }
    }

    public class CircuitBreakerOpenException : InvalidOperationException
    {
        public CircuitBreakerOpenException(TimeSpan retryAfter)
            : base($"Circuit breaker is open. Retry after {retryAfter.TotalSeconds:N0}s.")
        {
            RetryAfter = retryAfter;
        }

        public TimeSpan RetryAfter { get; }
    }
}
