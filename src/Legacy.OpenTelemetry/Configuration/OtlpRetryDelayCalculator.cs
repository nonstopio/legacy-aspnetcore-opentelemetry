namespace Legacy.OpenTelemetry
{
    using System;

    internal static class OtlpRetryDelayCalculator
    {
        private const long BaseRetryDelayMilliseconds = 200;
        private const int MaximumJitterMilliseconds = 199;
        private const int JitterUpperBoundExclusive = MaximumJitterMilliseconds + 1;
        private const long MaximumTimeSpanMilliseconds = long.MaxValue / TimeSpan.TicksPerMillisecond;

        public static TimeSpan GetDelay(int retryAttempt, Random jitterRandom)
        {
            if (jitterRandom == null)
            {
                throw new ArgumentNullException(nameof(jitterRandom));
            }

            var delayMilliseconds = GetDelayMilliseconds(
                retryAttempt,
                jitterRandom.Next(0, JitterUpperBoundExclusive));

            if (delayMilliseconds > MaximumTimeSpanMilliseconds)
            {
                throw new OverflowException("The configured retry delay exceeds the maximum TimeSpan value.");
            }

            return TimeSpan.FromMilliseconds(delayMilliseconds);
        }

        internal static long GetDelayMilliseconds(int retryAttempt, int jitterMilliseconds)
        {
            if (retryAttempt <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(retryAttempt));
            }

            if (jitterMilliseconds < 0 || jitterMilliseconds > MaximumJitterMilliseconds)
            {
                throw new ArgumentOutOfRangeException(nameof(jitterMilliseconds));
            }

            if (!TryGetExponentialDelayMilliseconds(retryAttempt, out var exponentialDelayMilliseconds) ||
                exponentialDelayMilliseconds > long.MaxValue - jitterMilliseconds)
            {
                throw new OverflowException("The configured retry delay cannot be represented safely.");
            }

            return exponentialDelayMilliseconds + jitterMilliseconds;
        }

        public static bool TryGetMaximumCumulativeDelayMilliseconds(
            int maxRetryCount,
            out long cumulativeDelayMilliseconds)
        {
            cumulativeDelayMilliseconds = 0;
            if (maxRetryCount < 0)
            {
                return false;
            }

            if (!TryGetExponentialDelayMilliseconds(maxRetryCount, out _))
            {
                return false;
            }

            for (var retryAttempt = 1; retryAttempt <= maxRetryCount; retryAttempt++)
            {
                TryGetExponentialDelayMilliseconds(retryAttempt, out var exponentialDelayMilliseconds);
                var maximumDelayMilliseconds = exponentialDelayMilliseconds + MaximumJitterMilliseconds;
                if (cumulativeDelayMilliseconds > long.MaxValue - maximumDelayMilliseconds)
                {
                    cumulativeDelayMilliseconds = 0;
                    return false;
                }

                cumulativeDelayMilliseconds += maximumDelayMilliseconds;
            }

            return true;
        }

        private static bool TryGetExponentialDelayMilliseconds(
            int retryAttempt,
            out long delayMilliseconds)
        {
            delayMilliseconds = BaseRetryDelayMilliseconds;
            for (var exponent = 0; exponent < retryAttempt; exponent++)
            {
                if (delayMilliseconds > long.MaxValue / 2)
                {
                    delayMilliseconds = 0;
                    return false;
                }

                delayMilliseconds *= 2;
            }

            return true;
        }
    }
}
