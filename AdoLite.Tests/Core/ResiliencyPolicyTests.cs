using System;
using AdoLite.Core.Base;
using AdoLite.Core.Services;
using Xunit;

namespace AdoLite.Tests.Core
{
    public class ResiliencyPolicyTests
    {
        private class TransientTestException : Exception { }

        [Fact]
        public void Retries_reads_for_transient_errors()
        {
            var options = new ResiliencyOptions
            {
                MaxRetries = 2,
                RetryWrites = false,
                EnableCircuitBreaker = false,
                InitialDelay = TimeSpan.Zero,
                BackoffFactor = 1,
                JitterFactor = 0
            };

            var policy = new ResiliencyPolicy(options, ex => ex is TransientTestException);
            int attempts = 0;

            var result = policy.Execute(() =>
            {
                attempts++;
                if (attempts < 3) throw new TransientTestException();
                return "ok";
            }, isWrite: false);

            Assert.Equal("ok", result);
            Assert.Equal(3, attempts); // initial try + 2 retries
        }

        [Fact]
        public void Does_not_retry_writes_when_disabled()
        {
            var options = new ResiliencyOptions
            {
                MaxRetries = 3,
                RetryWrites = false,
                EnableCircuitBreaker = false
            };

            var policy = new ResiliencyPolicy(options, ex => ex is TransientTestException);

            Assert.Throws<TransientTestException>(() =>
                policy.Execute<string>(() => throw new TransientTestException(), isWrite: true));
        }

        [Fact]
        public void Circuit_breaker_opens_after_threshold()
        {
            var options = new ResiliencyOptions
            {
                MaxRetries = 3,
                RetryWrites = true,
                EnableCircuitBreaker = true,
                CircuitBreakerFailureThreshold = 2,
                CircuitBreakerDuration = TimeSpan.FromSeconds(1),
                InitialDelay = TimeSpan.Zero,
                BackoffFactor = 1,
                JitterFactor = 0
            };

            var policy = new ResiliencyPolicy(options, ex => ex is TransientTestException);

            Assert.Throws<CircuitBreakerOpenException>(() =>
                policy.Execute<string>(() => throw new TransientTestException(), isWrite: false));
        }
    }
}
