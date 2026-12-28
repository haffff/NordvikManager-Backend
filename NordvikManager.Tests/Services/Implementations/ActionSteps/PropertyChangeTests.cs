using NordvikManager.Services.Interfaces;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // The Property step's Change: limits stop a change, they never move a value the other way.
    public class PropertyChangeTests
    {
        [Theory]
        [InlineData(10, -3, 0, 10, 7)]
        [InlineData(2, -5, 0, 10, 0)]
        [InlineData(8, 5, 0, 10, 10)]
        [InlineData(15, -2, 0, 10, 13)] // temporary HP above the maximum: damage doesn't cut it down to it
        [InlineData(15, 2, 0, 10, 15)]
        [InlineData(-4, 1, 0, 10, -3)]
        [InlineData(-4, -1, 0, 10, -4)]
        [InlineData(5, 0, 6, 4, 5)]
        public void Apply(int current, int amount, int min, int max, int expected) =>
            Assert.Equal(expected, new PropertyChange { Amount = amount, Min = min, Max = max }.Apply(current));

        [Theory]
        [InlineData("7", "7")]
        [InlineData(" -2.50 ", "-2.5")]
        [InlineData("+3", "3")]
        [InlineData("1,000", null)]
        [InlineData("1d6", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void Number_ReadsPlainNumbersOnly(string? text, string? stored) =>
            Assert.Equal(stored, PropertyChange.Number(text) is { } n ? PropertyChange.Text(n) : null);
    }
}
