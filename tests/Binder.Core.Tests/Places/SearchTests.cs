using System.Diagnostics;
using Binder.Core.Places;

namespace Binder.Core.Tests.Places;

public class SearchTests
{
    private static async Task<(List<string> Names, string Source)> Collect(string folder, string q)
    {
        var names = new List<string>();
        string source = "";
        await foreach (var batch in FileSearch.RunAsync(folder, q, showHidden: false, default))
        {
            names.AddRange(batch.Hits.Select(h => h.Name));
            source = batch.Source;
        }
        return (names, source);
    }

    [Fact]
    public async Task Scan_FindsNestedMatches()
    {
        using var t = new TempTree();
        t.File("report.txt"); t.File(@"a\Q3 report.pdf"); t.File(@"a\b\c\old-report.md"); t.File(@"a\notes.txt"); t.Dir(@"a\reports-archive");
        var (names, _) = await Collect(t.Root, "report");
        Assert.Equal(["old-report.md", "Q3 report.pdf", "report.txt", "reports-archive"], names.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Scan_IsCaseInsensitive()
    {
        using var t = new TempTree();
        t.File("ReadMe.MD");
        Assert.Single((await Collect(t.Root, "readme")).Names);
    }

    [Fact]
    public async Task Search_FallsBackWhenNotIndexed()
    {
        using var t = new TempTree();
        t.File("findme.txt");
        Assert.False(FileSearch.IsIndexed(t.Root));
        var (names, source) = await Collect(t.Root, "findme");
        Assert.Equal("scan", source);
        Assert.Single(names);
    }

    [Fact]
    public async Task Search_HitsCarryTheirFolder()
    {
        using var t = new TempTree();
        t.File(@"x\y\target.txt");
        await foreach (var batch in FileSearch.RunAsync(t.Root, "target", false, default))
            foreach (var hit in batch.Hits)
                Assert.Equal($"In {Path.Combine(t.Root, "x", "y")}", hit.Detail);
    }

    [Fact]
    public async Task Scan_ReportsLinks_ButDoesNotFollowThem()
    {
        using var t = new TempTree();
        string real = t.Dir("real");
        t.File(@"real\inside-target.txt");
        string link = Path.Combine(t.Root, "target-link");
        using (var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{real}\"") { CreateNoWindow = true, UseShellExecute = false }))
            mk!.WaitForExit();
        Assert.True(Directory.Exists(link));

        var (names, _) = await Collect(t.Root, "target");

        // The junction itself is found (reparse points such as OneDrive placeholders must not vanish from
        // results), but the file is found once, through the real folder only.
        Assert.Contains("target-link", names);
        Assert.Single(names, n => n == "inside-target.txt");
    }

    [Fact]
    public async Task Scan_Cancelled_StopsPromptly()
    {
        using var cts = new CancellationTokenSource();
        var sw = Stopwatch.StartNew();
        try
        {
            await foreach (var batch in FileSearch.RunAsync(@"C:\Windows", "e", false, cts.Token))
            {
                cts.Cancel(); // after the first batch
            }
        }
        catch (OperationCanceledException) { }
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"{sw.Elapsed}");
    }

    // ---- query syntax and content search (scan path: temp folders aren't indexed) ----------------------

    private static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static void Write(string path, string text, System.Text.Encoding encoding) =>
        Write(path, [.. encoding.GetPreamble(), .. encoding.GetBytes(text)]);

    [Fact]
    public async Task Content_MatchesInsideTextFile_CaseInsensitive()
    {
        using var t = new TempTree();
        Write(Path.Combine(t.Root, @"a\notes.txt"), "The Invoice Number is 42", new System.Text.UTF8Encoding(false));
        Write(Path.Combine(t.Root, "other.txt"), "nothing here", new System.Text.UTF8Encoding(false));
        var (names, _) = await Collect(t.Root, "content:\"invoice number\"");
        Assert.Equal(["notes.txt"], names);
    }

    [Fact]
    public async Task Content_AlsoMatchesNames()
    {
        using var t = new TempTree();
        t.File("invoice.txt");
        Write(Path.Combine(t.Root, "body.md"), "see invoice", System.Text.Encoding.UTF8);
        var (names, _) = await Collect(t.Root, "contains:invoice");
        Assert.Equal(["body.md", "invoice.txt"], names.Order());
    }

    [Fact]
    public async Task WithoutContent_FileContentsAreNotSearched()
    {
        using var t = new TempTree();
        Write(Path.Combine(t.Root, "body.md"), "see invoice", System.Text.Encoding.UTF8);
        Assert.Empty((await Collect(t.Root, "invoice")).Names);
    }

    [Fact]
    public async Task Content_SkipsBinaryFiles()
    {
        using var t = new TempTree();
        Write(Path.Combine(t.Root, "blob.txt"), [(byte)'x', 0, .. System.Text.Encoding.ASCII.GetBytes("secretword")]);
        Assert.Empty((await Collect(t.Root, "content:secretword")).Names);
    }

    [Fact]
    public async Task Content_SkipsNonTextExtensions()
    {
        using var t = new TempTree();
        Write(Path.Combine(t.Root, "photo.jpg"), System.Text.Encoding.ASCII.GetBytes("secretword"));
        Assert.Empty((await Collect(t.Root, "content:secretword")).Names);
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    [InlineData("utf-8")]
    public async Task Content_DetectsBom(string encodingName)
    {
        using var t = new TempTree();
        Write(Path.Combine(t.Root, "wide.log"), "line one\r\nError: Déjà vu happened\r\n", System.Text.Encoding.GetEncoding(encodingName));
        Assert.Equal(["wide.log"], (await Collect(t.Root, "content:déjà")).Names);
    }

    [Fact]
    public async Task Content_FindsTextAcrossReadChunks()
    {
        using var t = new TempTree();
        string body = new string('a', 65536 - 3) + "needle" + new string('b', 100);
        Write(Path.Combine(t.Root, "big.txt"), body, new System.Text.UTF8Encoding(false));
        Assert.Single((await Collect(t.Root, "content:needle")).Names);
    }

    [Fact]
    public async Task Kind_WithEmptyText_ListsEveryMatchBelow()
    {
        using var t = new TempTree();
        t.File("a.png"); t.File(@"x\b.JPG"); t.File(@"x\y\c.heic"); t.File("d.txt"); t.Dir("images.png.folder");
        var (names, _) = await Collect(t.Root, "kind:image");
        Assert.Equal(["a.png", "b.JPG", "c.heic"], names.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Kind_Folder_ListsFolders()
    {
        using var t = new TempTree();
        t.File(@"x\report.txt"); t.Dir(@"x\reports");
        Assert.Equal(["reports"], (await Collect(t.Root, "report kind:folder")).Names);
    }

    [Fact]
    public async Task Size_Filter()
    {
        using var t = new TempTree();
        t.File("small.bin", 100); t.File("big.bin", 5000); t.Dir("bin-folder");
        Assert.Equal(["big.bin"], (await Collect(t.Root, "bin size:>1KB")).Names);
        Assert.Equal(["small.bin"], (await Collect(t.Root, "bin size:<1KB")).Names);
    }

    [Fact]
    public async Task Date_Filter()
    {
        using var t = new TempTree();
        t.File("old.txt", modified: new DateTime(2020, 6, 1, 10, 0, 0));
        t.File("mid.txt", modified: new DateTime(2024, 5, 1, 23, 59, 0));
        t.File("new.txt");
        Assert.Equal(["mid.txt"], (await Collect(t.Root, "date:2024-05-01")).Names);
        Assert.Equal(["old.txt"], (await Collect(t.Root, "txt date:<2021-01-01")).Names);
        Assert.Equal(["new.txt"], (await Collect(t.Root, "date:today")).Names);
    }

    [Fact]
    public async Task Filters_ApplyToContentMatches()
    {
        using var t = new TempTree();
        Write(Path.Combine(t.Root, "a.txt"), "magic", System.Text.Encoding.UTF8);
        Write(Path.Combine(t.Root, "b.md"), "magic", System.Text.Encoding.UTF8);
        Assert.Equal(["b.md"], (await Collect(t.Root, "content:magic ext:md")).Names);
    }

    [Fact]
    public async Task SearchQueryOverload_Works()
    {
        using var t = new TempTree();
        t.File("one.png");
        var names = new List<string>();
        await foreach (var batch in FileSearch.RunAsync(t.Root, SearchQuery.Parse("kind:image", DateTime.Now), false, default))
            names.AddRange(batch.Hits.Select(h => h.Name));
        Assert.Equal(["one.png"], names);
    }

    // ---- index SQL ---------------------------------------------------------------------------------------

    private static string Sql(string input, string folder = @"C:\Users\me\Docs") =>
        FileSearch.BuildIndexSql(folder, SearchQuery.Parse(input, new DateTime(2026, 12, 5, 15, 30, 0)));

    /// <summary>The SQL with every '...' literal replaced by a placeholder; throws if a literal is unterminated.</summary>
    private static string OutsideLiterals(string sql)
    {
        var outside = new System.Text.StringBuilder();
        for (int i = 0; i < sql.Length; i++)
        {
            if (sql[i] != '\'') { outside.Append(sql[i]); continue; }
            i++;
            while (true)
            {
                if (i >= sql.Length) throw new Xunit.Sdk.XunitException("unterminated literal: " + sql);
                if (sql[i] == '\'' && i + 1 < sql.Length && sql[i + 1] == '\'') { i += 2; continue; }
                if (sql[i] == '\'') break;
                i++;
            }
            outside.Append("<lit>");
        }
        return outside.ToString();
    }

    [Theory]
    [InlineData("file:C:/Users/me/Desktop/a b.txt", @"C:\Users\me\Desktop\a b.txt")]
    [InlineData("file://server/share/x.txt", @"\\server\share\x.txt")]
    [InlineData("mapi://whatever", null)]
    [InlineData("", null)]
    public void IndexUrl_ToPath(string url, string? path) => Assert.Equal(path, FileSearch.PathFromIndexUrl(url));

    [Fact]
    public void Sql_SelectsItemUrl_NotTheLocalizedDisplayPath() =>
        Assert.StartsWith("SELECT TOP 5000 System.ItemUrl FROM SystemIndex WHERE ", Sql("x"));

    [Fact]
    public void Sql_NameOnly()
    {
        string sql = Sql("report");
        Assert.Contains("SCOPE='file:C:/Users/me/Docs'", sql);
        Assert.Contains("System.FileName LIKE '%report%'", sql);
        Assert.DoesNotContain("CONTAINS", sql);
    }

    [Fact]
    public void Sql_EmptyText_HasNoNameCondition()
    {
        string sql = Sql("");
        Assert.DoesNotContain("LIKE", sql);
        Assert.DoesNotContain("CONTAINS", sql);
    }

    [Fact]
    public void Sql_Content_OrsNameAndContents()
    {
        string sql = Sql("content:\"due date\"");
        Assert.Contains("(System.FileName LIKE '%due date%' OR CONTAINS(*, '\"due date\"'))", sql);
    }

    [Theory]
    [InlineData("'; DROP TABLE SystemIndex; --")]
    [InlineData("content:\"'; DROP TABLE SystemIndex; --\"")]
    [InlineData("content:x'); DROP TABLE SystemIndex; --")]
    [InlineData("it's")]
    [InlineData("content:it''s")]
    public void Sql_QuotesCannotEscapeTheLiteral(string input)
    {
        string outside = OutsideLiterals(Sql(input));
        Assert.DoesNotContain("DROP", outside);
        Assert.DoesNotContain(";", outside);
        Assert.DoesNotContain("--", outside);
    }

    [Fact]
    public void Sql_FolderWithQuote_IsEscaped()
    {
        string sql = Sql("x", @"C:\Bob's; DROP");
        Assert.Contains("SCOPE='file:C:/Bob''s; DROP'", sql);
        Assert.DoesNotContain("DROP", OutsideLiterals(sql));
    }

    [Fact]
    public void Sql_SingleQuotesAreDoubled()
    {
        string sql = Sql("content:it's");
        Assert.Contains("LIKE '%it''s%'", sql);
        Assert.Contains("CONTAINS(*, '\"it''s\"')", sql);
    }

    [Fact]
    public void Sql_DoubleQuotesInPhrase_AreStripped()
    {
        string sql = Sql("content:say\"hi\"there");
        Assert.Contains("CONTAINS(*, '\"sayhithere\"')", sql);
    }

    [Fact]
    public void Sql_LikeWildcards_AreLiteral()
    {
        string sql = Sql("50%_off[1]");
        Assert.Contains("LIKE '%50[%][_]off[[]1]%'", sql);
    }

    [Fact]
    public void Sql_ContainsWildcard_IsNeutralised()
    {
        string sql = Sql("content:ab*");
        Assert.Contains("CONTAINS(*, '\"ab\"')", sql);
    }

    [Fact]
    public void Sql_PunctuationOnlyPhrase_SkipsContains()
    {
        string sql = Sql("content:\"* *\"");
        Assert.DoesNotContain("CONTAINS", sql);
        Assert.Contains("LIKE '%* *%'", sql);
    }

    [Fact]
    public void Sql_Kinds()
    {
        string sql = Sql("ext:psd kind:pdf");
        Assert.Contains("System.FileExtension = '.psd'", sql);
        Assert.Contains("System.FileExtension = '.pdf'", sql);
        Assert.Contains(" OR ", sql);
        Assert.Contains("System.ItemType = 'Directory'", Sql("kind:folder"));
        Assert.Contains("System.ItemType <> 'Directory'", Sql("kind:file"));
        Assert.Contains("(System.ItemType = 'Directory' OR System.FileExtension = '.pdf')", Sql("kind:folder kind:pdf"));
    }

    [Fact]
    public void Sql_Size()
    {
        string sql = Sql("size:10MB..1GB");
        Assert.Contains($"System.Size >= {10L * 1024 * 1024}", sql);
        Assert.Contains($"System.Size <= {1024L * 1024 * 1024}", sql);
    }

    [Fact]
    public void Sql_Date_IsUtc()
    {
        string sql = Sql("date:2024-05-01");
        string after = new DateTime(2024, 5, 1).ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss");
        string before = new DateTime(2024, 5, 2).ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss");
        Assert.Contains($"System.DateModified >= '{after}'", sql);
        Assert.Contains($"System.DateModified < '{before}'", sql);
    }
}
