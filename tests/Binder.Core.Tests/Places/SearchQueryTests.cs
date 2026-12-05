using Binder.Core.Places;

namespace Binder.Core.Tests.Places;

public class SearchQueryTests
{
    // Saturday 5 December 2026, mid-afternoon. That week's Monday is 30 November.
    private static readonly DateTime Now = new(2026, 12, 5, 15, 30, 0);

    private static SearchQuery P(string input) => SearchQuery.Parse(input, Now);

    private const long KB = 1024, MB = KB * 1024, GB = MB * 1024, TB = GB * 1024;

    // ---- text ------------------------------------------------------------------------------------------

    [Fact]
    public void PlainText_IsJoinedBySingleSpaces_AndHasNoFilters()
    {
        var q = P("  quarterly   report  ");
        Assert.Equal("quarterly report", q.Text);
        Assert.False(q.HasFilters);
        Assert.False(q.Contents);
        Assert.Empty(q.Extensions);
    }

    [Fact]
    public void Empty_And_Null()
    {
        Assert.Equal("", P("").Text);
        Assert.Equal("", P("   ").Text);
        Assert.Equal("", SearchQuery.Parse(null!, Now).Text);
        Assert.False(P("").HasFilters);
    }

    [Fact]
    public void QuotedPhrase_StaysOnePhrase()
    {
        var q = P("\"annual  plan\" draft");
        Assert.Equal("annual  plan draft", q.Text);
    }

    [Fact]
    public void QuotedKeyValue_IsPlainText()
    {
        var q = P("\"kind:image\"");
        Assert.Equal("kind:image", q.Text);
        Assert.False(q.HasFilters);
    }

    [Fact]
    public void UnterminatedQuote_DoesNotThrow()
    {
        Assert.Equal("open phrase", P("\"open phrase").Text);
        Assert.Equal(["pdf"], P("kind:\"pdf").Extensions);
    }

    [Fact]
    public void UnknownKey_IsPlainText()
    {
        var q = P("author:bob report");
        Assert.Equal("author:bob report", q.Text);
        Assert.False(q.HasFilters);
    }

    [Fact]
    public void KeyWithEmptyValue_IsPlainText()
    {
        var q = P("kind: size: date:");
        Assert.Equal("kind: size: date:", q.Text);
        Assert.False(q.HasFilters);
    }

    [Fact]
    public void Keys_AreCaseInsensitive()
    {
        var q = P("KIND:Image Size:>1MB DATE:Today");
        Assert.Contains("png", q.Extensions);
        Assert.Equal(MB + 1, q.MinSize);
        Assert.Equal(Now.Date, q.ModifiedAfter);
        Assert.Equal("", q.Text);
    }

    // ---- kind ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("document", "docx")]
    [InlineData("document", "md")]
    [InlineData("image", "heic")]
    [InlineData("picture", "jpg")]
    [InlineData("video", "mkv")]
    [InlineData("music", "flac")]
    [InlineData("audio", "mp3")]
    [InlineData("archive", "7z")]
    [InlineData("text", "yaml")]
    [InlineData("pdf", "pdf")]
    public void Kind_Categories(string category, string ext)
    {
        var q = P($"kind:{category}");
        Assert.Contains(ext, q.Extensions);
        Assert.True(q.HasFilters);
        Assert.False(q.FoldersOnly);
    }

    [Fact]
    public void Kind_Pdf_IsJustPdf() => Assert.Equal(["pdf"], P("kind:pdf").Extensions);

    [Theory]
    [InlineData("kind:psd")]
    [InlineData("ext:psd")]
    [InlineData("type:.psd")]
    [InlineData("EXT:.PSD")]
    [InlineData("ext:\"psd\"")]
    public void Kind_Extension(string input)
    {
        var q = P(input);
        Assert.Equal(["psd"], q.Extensions);
        Assert.Equal("", q.Text);
    }

    [Fact]
    public void Kind_Folder()
    {
        var q = P("kind:folder stuff");
        Assert.True(q.FoldersOnly);
        Assert.False(q.FilesOnly);
        Assert.Empty(q.Extensions);
        Assert.Equal("stuff", q.Text);
        Assert.True(q.HasFilters);
    }

    [Fact]
    public void Kind_File() => Assert.True(P("kind:file").FilesOnly);

    [Fact]
    public void Kind_Several_AreOred_AndDistinct()
    {
        var q = P("kind:pdf ext:psd kind:pdf kind:document");
        Assert.Contains("pdf", q.Extensions);
        Assert.Contains("psd", q.Extensions);
        Assert.Contains("docx", q.Extensions);
        Assert.Equal(q.Extensions.Count, q.Extensions.Distinct().Count());
    }

    [Theory]
    [InlineData("kind:p'sd")]
    [InlineData("ext:a/b")]
    [InlineData("ext:.")]
    [InlineData("kind:ab%cd")]
    public void Kind_MalformedExtension_IsPlainText(string input)
    {
        var q = P(input);
        Assert.Empty(q.Extensions);
        Assert.Equal(input, q.Text);
    }

    // ---- date ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("date:today", "2026-12-05", "2026-12-06")]
    [InlineData("modified:yesterday", "2026-12-04", "2026-12-05")]
    [InlineData("date:thisweek", "2026-11-30", "2026-12-07")]
    [InlineData("date:lastweek", "2026-11-23", "2026-11-30")]
    [InlineData("date:thismonth", "2026-12-01", "2027-01-01")]
    [InlineData("date:thisyear", "2026-01-01", "2027-01-01")]
    [InlineData("date:lastyear", "2025-01-01", "2026-01-01")]
    [InlineData("date:2024-05-01", "2024-05-01", "2024-05-02")]
    [InlineData("date:2024-01-01..2024-03-31", "2024-01-01", "2024-04-01")]
    [InlineData("date:>2024-05-01", "2024-05-02", null)]
    [InlineData("date:>=2024-05-01", "2024-05-01", null)]
    [InlineData("date:<2024-05-01", null, "2024-05-01")]
    [InlineData("date:<=2024-05-01", null, "2024-05-02")]
    [InlineData("date:\"2024-05-01\"", "2024-05-01", "2024-05-02")]
    public void Date_Forms(string input, string? after, string? before)
    {
        var q = P(input);
        Assert.Equal(after is null ? null : DateTime.Parse(after), q.ModifiedAfter);
        Assert.Equal(before is null ? null : DateTime.Parse(before), q.ModifiedBefore);
        Assert.Equal("", q.Text);
        Assert.True(q.HasFilters);
    }

    [Fact]
    public void Date_ThisWeek_OnMonday_StartsThatDay()
    {
        var q = SearchQuery.Parse("date:thisweek", new DateTime(2026, 11, 30, 0, 5, 0));
        Assert.Equal(new DateTime(2026, 11, 30), q.ModifiedAfter);
    }

    [Fact]
    public void Date_ThisWeek_OnSunday_StartsPreviousMonday()
    {
        var q = SearchQuery.Parse("date:thisweek", new DateTime(2026, 12, 6, 23, 0, 0));
        Assert.Equal(new DateTime(2026, 11, 30), q.ModifiedAfter);
    }

    [Theory]
    [InlineData("date:someday")]
    [InlineData("date:2024-13-01")]
    [InlineData("date:2024-02-30")]
    [InlineData("date:>")]
    [InlineData("date:2024-01-01..")]
    [InlineData("date:..2024-01-01")]
    [InlineData("date:2024-03-01..2024-01-01")]
    [InlineData("modified:5/1/2024")]
    public void Date_Malformed_IsPlainText(string input)
    {
        var q = P(input);
        Assert.Null(q.ModifiedAfter);
        Assert.Null(q.ModifiedBefore);
        Assert.Equal(input, q.Text);
    }

    // ---- size ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("size:>10MB", 10 * MB + 1, null)]
    [InlineData("size:>=10MB", 10 * MB, null)]
    [InlineData("size:<500KB", null, 500 * KB - 1)]
    [InlineData("size:<=500kb", null, 500 * KB)]
    [InlineData("size:10MB..1GB", 10 * MB, GB)]
    [InlineData("size:>1.5GB", (long)(1.5 * GB) + 1, null)]
    [InlineData("size:>2TB", 2 * TB + 1, null)]
    [InlineData("size:>100B", 101L, null)]
    [InlineData("size:>100", 101L, null)]
    [InlineData("size:empty", 0L, 0L)]
    [InlineData("size:tiny", null, 16 * KB - 1)]
    [InlineData("size:small", 16 * KB, MB - 1)]
    [InlineData("size:medium", MB, 128 * MB - 1)]
    [InlineData("size:large", 128 * MB, GB - 1)]
    [InlineData("size:huge", GB, null)]
    [InlineData("size:HUGE", GB, null)]
    [InlineData("size:\">10MB\"", 10 * MB + 1, null)]
    public void Size_Forms(string input, long? min, long? max)
    {
        var q = P(input);
        Assert.Equal(min, q.MinSize);
        Assert.Equal(max, q.MaxSize);
        Assert.Equal("", q.Text);
        Assert.True(q.HasFilters);
    }

    [Theory]
    [InlineData("size:big")]
    [InlineData("size:>10XB")]
    [InlineData("size:>-5MB")]
    [InlineData("size:>")]
    [InlineData("size:1GB..10MB")]
    [InlineData("size:1..2..3")]
    [InlineData("size:>1,5GB")]
    [InlineData("size:>99999999999999TB")]
    public void Size_Malformed_IsPlainText(string input)
    {
        var q = P(input);
        Assert.Null(q.MinSize);
        Assert.Null(q.MaxSize);
        Assert.Equal(input, q.Text);
    }

    // ---- content ---------------------------------------------------------------------------------------

    [Fact]
    public void Content_SetsContents_AndBecomesText()
    {
        var q = P("content:invoice");
        Assert.True(q.Contents);
        Assert.Equal("invoice", q.Text);
    }

    [Fact]
    public void Contains_IsAppendedToText_InOrder()
    {
        var q = P("acme contains:invoice 2024");
        Assert.True(q.Contents);
        Assert.Equal("acme invoice 2024", q.Text);
    }

    [Fact]
    public void Content_QuotedPhrase()
    {
        var q = P("content:\"due  date\" kind:text");
        Assert.True(q.Contents);
        Assert.Equal("due  date", q.Text);
        Assert.Contains("txt", q.Extensions);
    }

    [Fact]
    public void Content_IsNotAFilter() => Assert.False(P("content:x").HasFilters);

    // ---- combined --------------------------------------------------------------------------------------

    [Fact]
    public void Combined()
    {
        var q = P("budget kind:document date:thisyear size:<1MB");
        Assert.Equal("budget", q.Text);
        Assert.Contains("xlsx", q.Extensions);
        Assert.Equal(new DateTime(2026, 1, 1), q.ModifiedAfter);
        Assert.Equal(MB - 1, q.MaxSize);
    }

    [Fact]
    public void LaterDateOrSize_Wins()
    {
        var q = P("date:today date:2024-05-01 size:tiny size:huge");
        Assert.Equal(new DateTime(2024, 5, 1), q.ModifiedAfter);
        Assert.Equal(GB, q.MinSize);
        Assert.Null(q.MaxSize);
    }

    // ---- Matches ---------------------------------------------------------------------------------------

    [Fact]
    public void Matches_KindSizeDate()
    {
        using var t = new TempTree();
        var png = new FileInfo(t.File("a.png", 10, new DateTime(2024, 5, 1, 12, 0, 0)));
        var txt = new FileInfo(t.File("b.txt", 2000, new DateTime(2023, 1, 1)));
        var dir = new DirectoryInfo(t.Dir("pics"));

        Assert.True(P("kind:image").Matches(png));
        Assert.False(P("kind:image").Matches(txt));
        Assert.False(P("kind:image").Matches(dir));
        Assert.True(P("kind:folder").Matches(dir));
        Assert.False(P("kind:folder").Matches(png));
        Assert.True(P("kind:folder kind:image").Matches(png));
        Assert.True(P("kind:folder kind:image").Matches(dir));
        Assert.False(P("kind:file").Matches(dir));
        Assert.True(P("kind:file").Matches(txt));

        Assert.True(P("size:>1KB").Matches(txt));
        Assert.False(P("size:>1KB").Matches(png));
        Assert.False(P("size:<1KB").Matches(dir)); // size filters only match files
        Assert.True(P("size:<1KB").Matches(png));

        Assert.True(P("date:2024-05-01").Matches(png));
        Assert.False(P("date:2024-05-01").Matches(txt));
        Assert.True(P("date:<2024-01-01").Matches(txt));
        Assert.True(P("date:2024-01-01..2024-12-31").Matches(png));

        Assert.True(P("anything").Matches(png)); // text is not applied
        Assert.True(P("").Matches(dir));
    }
}
