using System;
using System.Threading;

namespace AdoLite.Core.Base
{
    /// <summary>
    /// Configures retry and circuit breaker behavior for database operations.
    /// </summary>
    public class ResiliencyOptions
    {
        /// <summary>
        /// Enables or disables the resiliency pipeline entirely.
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Maximum number of retry attempts for transient failures.
        /// </summary>
        public int MaxRetries { get; set; } = 3;

        /// <summary>
        /// Initial backoff delay applied before the first retry.
        /// </summary>
        public TimeSpan InitialDelay { get; set; } = TimeSpan.FromMilliseconds(200);

        /// <summary>
        /// Multiplier applied to the delay for each retry attempt (exponential backoff).
        /// </summary>
        public double BackoffFactor { get; set; } = 2.0;

        /// <summary>
        /// Random jitter factor (0-1) added to each backoff delay to avoid thundering herd.
        /// </summary>
        public double JitterFactor { get; set; } = 0.25;

        /// <summary>
        /// Caps the delay between retries to avoid unbounded wait times.
        /// </summary>
        public TimeSpan? MaxDelay { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Whether writes are allowed to be retried. Keep false for safety unless idempotency is guaranteed.
        /// </summary>
        public bool RetryWrites { get; set; }

        /// <summary>
        /// Enables or disables the circuit breaker. When disabled, failures will not trip the breaker.
        /// </summary>
        public bool EnableCircuitBreaker { get; set; } = true;

        /// <summary>
        /// Number of consecutive failures required to open the circuit breaker.
        /// </summary>
        public int CircuitBreakerFailureThreshold { get; set; } = 5;

        /// <summary>
        /// Duration to keep the circuit open before allowing new attempts.
        /// </summary>
        public TimeSpan CircuitBreakerDuration { get; set; } = TimeSpan.FromSeconds(30);
    }
}
