namespace Legacy.OpenTelemetry.Core.Tests
{
    using System;
    using Xunit;

    public sealed class OtlpRetryDelayCalculatorTests
    {
        [Theory]
        [InlineData(1, 0, 400)]
        [InlineData(1, 199, 599)]
        [InlineData(2, 0, 800)]
        [InlineData(3, 100, 1700)]
        public void GetDelayMilliseconds_ReturnsExponentialDelayPlusJitter(
            int attempt,
            int jitter,
            long expected)
        {
            Assert.Equal(expected, OtlpRetryDelayCalculator.GetDelayMilliseconds(attempt, jitter));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(-1, 0)]
        [InlineData(1, -1)]
        [InlineData(1, 200)]
        public void GetDelayMilliseconds_RejectsInvalidArguments(int attempt, int jitter)
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => OtlpRetryDelayCalculator.GetDelayMilliseconds(attempt, jitter));
        }

        [Fact]
        public void GetDelay_RejectsNullRandom()
        {
            Assert.Throws<ArgumentNullException>(() => OtlpRetryDelayCalculator.GetDelay(1, null));
        }

        [Fact]
        public void GetDelay_UsesProvidedRandom()
        {
            var delay = OtlpRetryDelayCalculator.GetDelay(1, new FixedRandom(25));

            Assert.Equal(TimeSpan.FromMilliseconds(425), delay);
        }

        [Fact]
        public void GetDelay_RejectsDelayThatDoesNotFitInTimeSpan()
        {
            Assert.Throws<OverflowException>(() => OtlpRetryDelayCalculator.GetDelay(55, new FixedRandom(0)));
        }

        [Theory]
        [InlineData(0, true, 0)]
        [InlineData(1, true, 599)]
        [InlineData(3, true, 3397)]
        [InlineData(-1, false, 0)]
        [InlineData(55, false, 0)]
        [InlineData(100, false, 0)]
        public void TryGetMaximumCumulativeDelayMilliseconds_HandlesBoundaries(
            int retries,
            bool expectedResult,
            long expectedDelay)
        {
            var result = OtlpRetryDelayCalculator.TryGetMaximumCumulativeDelayMilliseconds(retries, out var delay);

            Assert.Equal(expectedResult, result);
            Assert.Equal(expectedDelay, delay);
        }

        [Fact]
        public void GetDelayMilliseconds_ThrowsOnOverflow()
        {
            Assert.Throws<OverflowException>(() => OtlpRetryDelayCalculator.GetDelayMilliseconds(100, 0));
        }

        private sealed class FixedRandom : Random
        {
            private readonly int value;

            public FixedRandom(int value)
            {
                this.value = value;
            }

            public override int Next(int minValue, int maxValue)
            {
                return this.value;
            }
        }
    }
}
