using MaiChartManager.Utils;

namespace MaiChartManager.Tests.Utils;

public class AppCompatFlagsTests
{
    private const string Flag = AppCompatFlags.DisableFullscreenOptimizations;

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("~ ", false)]
    [InlineData("~ HIGHDPIAWARE", false)]
    [InlineData("~ DISABLEDXMAXIMIZEDWINDOWEDMODE_EXTRA", false)]
    [InlineData("~ DISABLEDXMAXIMIZEDWINDOWEDMODE", true)]
    [InlineData("DISABLEDXMAXIMIZEDWINDOWEDMODE", true)]
    [InlineData("~ HIGHDPIAWARE DISABLEDXMAXIMIZEDWINDOWEDMODE RUNASADMIN", true)]
    [InlineData("~ disabledxmaximizedwindowedmode", true)]
    public void ContainsFlag_MatchesWholeTokenCaseInsensitively(string? raw, bool expected)
    {
        Assert.Equal(expected, AppCompatFlags.ContainsFlag(raw, Flag));
    }

    [Fact]
    public void AddFlagToValue_FromNull_AddsTildePrefix()
    {
        Assert.Equal($"~ {Flag}", AppCompatFlags.AddFlagToValue(null, Flag));
    }

    [Fact]
    public void AddFlagToValue_PreservesExistingFlagsAndTildeStyle()
    {
        Assert.Equal($"~ HIGHDPIAWARE {Flag}", AppCompatFlags.AddFlagToValue("~ HIGHDPIAWARE", Flag));
        Assert.Equal($"HIGHDPIAWARE {Flag}", AppCompatFlags.AddFlagToValue("HIGHDPIAWARE", Flag));
    }

    [Fact]
    public void AddFlagToValue_AlreadyPresent_ReturnsOriginalValue()
    {
        const string original = "~ HIGHDPIAWARE disabledxmaximizedwindowedmode";
        Assert.Equal(original, AppCompatFlags.AddFlagToValue(original, Flag));
    }

    [Fact]
    public void RemoveFlagFromValue_Null_ReturnsNull()
    {
        Assert.Null(AppCompatFlags.RemoveFlagFromValue(null, Flag));
    }

    [Theory]
    [InlineData($"~ {Flag}")]
    [InlineData(Flag)]
    [InlineData("~ disabledxmaximizedwindowedmode DISABLEDXMAXIMIZEDWINDOWEDMODE")]
    public void RemoveFlagFromValue_LastFlagRemoved_ReturnsNull(string raw)
    {
        Assert.Null(AppCompatFlags.RemoveFlagFromValue(raw, Flag));
    }

    [Fact]
    public void RemoveFlagFromValue_PreservesOtherFlagsAndTildeStyle()
    {
        Assert.Equal(
            "~ HIGHDPIAWARE RUNASADMIN",
            AppCompatFlags.RemoveFlagFromValue("~ HIGHDPIAWARE DISABLEDXMAXIMIZEDWINDOWEDMODE RUNASADMIN", Flag));
        Assert.Equal(
            "HIGHDPIAWARE RUNASADMIN",
            AppCompatFlags.RemoveFlagFromValue("HIGHDPIAWARE disabledxmaximizedwindowedmode RUNASADMIN", Flag));
    }

    [Fact]
    public void RemoveFlagFromValue_FlagAbsent_PreservesOriginalFlagsAndStyle()
    {
        Assert.Equal("~ HIGHDPIAWARE", AppCompatFlags.RemoveFlagFromValue("~ HIGHDPIAWARE", Flag));
        Assert.Equal("HIGHDPIAWARE", AppCompatFlags.RemoveFlagFromValue("HIGHDPIAWARE", Flag));
    }
}
