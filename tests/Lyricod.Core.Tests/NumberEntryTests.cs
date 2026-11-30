namespace Lyricod.Core.Tests;

public class NumberEntryTests
{
    [Theory]
    [InlineData("55", 55.0)]
    [InlineData("55%", 55.0)]
    [InlineData(" 55 % ", 55.0)]
    [InlineData("５５％", 55.0)] // full-width, as an input method types it
    [InlineData("150", 90.0)]
    [InlineData("-3", 10.0)]
    [InlineData("33.6", 34.0)]
    [InlineData("33,6", 34.0)]
    [InlineData("50.5", 51.0)]
    public void TakesANumberWithinTheSlider(string text, double expected) =>
        Assert.Equal(expected, NumberEntry.Parse(text, 10, 90, 1));

    [Theory]
    [InlineData("")]
    [InlineData("%")]
    [InlineData("abc")]
    [InlineData("5 5")]
    [InlineData("NaN")]
    [InlineData("99999999999")]
    public void LeavesAnythingElse(string text) => Assert.Null(NumberEntry.Parse(text, 10, 90, 1));

    [Fact]
    public void LeavesTextThatIsNotUnicode()
    {
        Assert.Null(NumberEntry.Parse("5" + (char)0xD800, 10, 90, 1));
        Assert.Null(NumberEntry.Parse("5" + (char)0xFFFE, 10, 90, 1));
    }

    [Fact]
    public void TakesPoints() => Assert.Equal(30, NumberEntry.Parse("30 pt", 18, 48, 1));

    [Fact]
    public void StepsCountFromTheMinimum() => Assert.Equal(13, NumberEntry.Parse("12", 10, 90, 3));
}
