using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class GradeMathTests
{
    [Fact]
    public void Average_ComputesPercentByScoreAndMaxSum()
    {
        var average = GradeMath.Average([(8, 10), (7, 10)]);

        Assert.NotNull(average);
        Assert.Equal(75, average!.Percent, 3);
        Assert.Equal(7.5, average.Score, 3);
        Assert.Equal(10, average.Max, 3);
        Assert.Equal(2, average.Count);
    }

    [Fact]
    public void Average_IgnoresZeroAndEmptyResults()
    {
        Assert.Null(GradeMath.Average([]));
        Assert.Null(GradeMath.Average([(5, 0)]));
    }

    [Fact]
    public void Average_WeightsByMaxScore()
    {
        var average = GradeMath.Average([(10, 10), (5, 20)]);

        Assert.NotNull(average);
        Assert.Equal(50, average!.Percent, 3);
        Assert.Equal(7.5, average.Score, 3);
        Assert.Equal(15, average.Max, 3);
    }

    [Theory]
    [InlineData(null, 0, "0%", "—")]
    [InlineData(58.0, 58, "58%", "58")]
    [InlineData(58.5, 59, "59%", "59")]
    [InlineData(99.9, 100, "100%", "100")]
    public void PercentHelpers_MatchRoundedValue(double? percent, int expectedInt, string expectedWidth, string expectedValue)
    {
        var average = percent is null ? null : new GradeAverage(percent.Value, 4, 5, 1);

        Assert.Equal(expectedInt, GradeMath.PercentInt(average));
        Assert.Equal(expectedWidth, GradeMath.PercentWidth(average));
        Assert.Equal(expectedValue, GradeMath.PercentValue(average));
    }

    [Theory]
    [InlineData(null, "tone-slate")]
    [InlineData(75.0, "tone-mint")]
    [InlineData(74.9, "tone-amber")]
    [InlineData(50.0, "tone-amber")]
    [InlineData(49.9, "tone-rose")]
    public void Tone_UsesThresholds(double? percent, string expected)
    {
        Assert.Equal(expected, GradeMath.Tone(percent));
    }

    [Fact]
    public void ScoreLabel_FormatsWithCommaAndRound()
    {
        var average = new GradeAverage(77.8, 18.64, 23.95, 2);

        Assert.Equal("18,6 из 24", GradeMath.ScoreLabel(average));
    }

    [Theory]
    [InlineData(0, "0 Б")]
    [InlineData(1023, "1023 Б")]
    [InlineData(1024, "1 КБ")]
    [InlineData(1024 * 1024, "1 МБ")]
    [InlineData(1536L * 1024 * 1024, "1,5 ГБ")]
    public void SizeLabel_FormatsUnits(long bytes, string expected)
    {
        Assert.Equal(expected, GradeMath.SizeLabel(bytes));
    }

    [Theory]
    [InlineData(25, "25 МБ")]
    [InlineData(1024, "1 ГБ")]
    [InlineData(2048, "2 ГБ")]
    [InlineData(1500, "1500 МБ")]
    public void SystemSetting_FormatMegabytes(int value, string expected)
    {
        Assert.Equal(expected, SystemSetting.FormatMegabytes(value));
    }
}
