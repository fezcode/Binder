using Binder.Core.Settings;

namespace Binder.Core.Tests;

public class AccentTextTests
{
    [Theory]
    [InlineData("#B8327A")] // magenta, the default
    [InlineData("#0A84FF")] // blue
    [InlineData("#8E8E93")] // graphite
    [InlineData("#000000")]
    public void DarkOrMidAccents_GetWhiteText(string accent) => Assert.Equal("#FFFFFF", ThemePalette.TextOn(accent));

    [Theory]
    [InlineData("#FFE066")] // pale yellow: white text would be unreadable
    [InlineData("#A8E6CF")] // mint
    [InlineData("#FFFFFF")]
    public void LightAccents_GetDarkText(string accent) => Assert.Equal("#1D1D1F", ThemePalette.TextOn(accent));

    [Fact]
    public void ABadValue_FallsBackToWhite() => Assert.Equal("#FFFFFF", ThemePalette.TextOn("nonsense"));
}
