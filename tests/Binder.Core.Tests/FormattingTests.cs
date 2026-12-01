using System.Globalization;
using Binder.Core.Formatting;

namespace Binder.Core.Tests;

public class FormattingTests
{
    private static readonly CultureInfo gb = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo tr = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly DateTime now = new(2026, 11, 30, 10, 52, 0);
    private static readonly Func<string, double> len = s => s.Length;

    [Fact]
    public void Size_Bytes() => Assert.Equal("449 bytes", SizeFormatter.Item(449, false, gb));

    [Fact]
    public void Size_OneByteAndZero()
    {
        Assert.Equal("1 byte", SizeFormatter.Item(1, false, gb));
        Assert.Equal("Zero bytes", SizeFormatter.Item(0, false, gb));
    }

    [Fact]
    public void Size_KilobytesRoundedWhole() => Assert.Equal("24 KB", SizeFormatter.Item(24_300, false, gb));

    [Fact]
    public void Size_MegabytesOneDecimalInCulture() => Assert.Equal("1,2 MB", SizeFormatter.Item(1_200_000, false, tr));

    [Fact]
    public void Size_FolderIsDashes() => Assert.Equal("--", SizeFormatter.Item(null, true, gb));

    [Fact]
    public void FreeSpace_TwoDecimals() => Assert.Equal("431,05 GB", SizeFormatter.FreeSpace(431_050_000_000, tr));

    [Fact]
    public void Date_OlderShowsDayMonthYear() =>
        Assert.Equal("23 Nov 2026 at 12:56", DateFormatter.Modified(new(2026, 11, 23, 12, 56, 0), now, gb));

    [Fact]
    public void Date_Today() =>
        Assert.Equal("Today at 09:15", DateFormatter.Modified(new(2026, 11, 30, 9, 15, 0), now, gb));

    [Fact]
    public void Date_Yesterday() =>
        Assert.Equal("Yesterday at 23:59", DateFormatter.Modified(new(2026, 11, 29, 23, 59, 0), now, gb));

    [Fact]
    public void MiddleTruncate_FitsUnchanged() =>
        Assert.Equal("request-and-failure-logs.json", NameTruncator.MiddleTruncate("request-and-failure-logs.json", 40, len));

    [Fact]
    public void MiddleTruncate_CutsMiddleKeepsEnd()
    {
        var cut = NameTruncator.MiddleTruncate("request-and-failure-logs-page2.json", 22, len);
        Assert.True(cut.Length <= 22, cut);
        Assert.Contains("…", cut);
        Assert.StartsWith("request", cut);
        Assert.EndsWith("page2.json", cut);
    }

    [Fact]
    public void MiddleTruncate_NeverSplitsSurrogatePair()
    {
        var cut = NameTruncator.MiddleTruncate("😀😀😀😀😀😀😀😀😀😀😀😀.txt", 9, len);
        Assert.Contains("…", cut);
        for (int i = 0; i < cut.Length; i++)
        {
            if (char.IsHighSurrogate(cut[i])) Assert.True(i + 1 < cut.Length && char.IsLowSurrogate(cut[i + 1]), cut);
            if (char.IsLowSurrogate(cut[i])) Assert.True(i > 0 && char.IsHighSurrogate(cut[i - 1]), cut);
        }
    }

    [Fact]
    public void Status_Selected() =>
        Assert.Equal("1 of 66 selected, 431,05 GB available", StatusText.Build(1, 66, 431_050_000_000, tr));

    [Fact]
    public void Status_NoneSelected() =>
        Assert.Equal("66 items, 431,05 GB available", StatusText.Build(0, 66, 431_050_000_000, tr));

    [Fact]
    public void Status_OneItemNoFreeSpace() => Assert.Equal("1 item", StatusText.Build(0, 1, null, gb));
}
