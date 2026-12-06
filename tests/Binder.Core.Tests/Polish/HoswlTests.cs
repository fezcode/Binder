using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Binder.Core.Polish;

namespace Binder.Core.Tests.Polish;

public class HoswlProtocolTests
{
    private static readonly HoswlMenu[] Sample =
    [
        new("file", "File",
        [
            new HoswlItem("file.newtab", "New Tab", Key: "Ctrl+T"),
            HoswlItem.Separator,
            new HoswlItem("file.recent", "Open Recent", Items: [new HoswlItem("recent.0", "Docs")]),
        ]),
        new("view", "View", [new HoswlItem("view.list", "as List", Check: true), new HoswlItem("view.old", "Old", Enabled: false)]),
    ];

    [Fact]
    public void Hello_HasTheRequiredFields()
    {
        var o = JsonDocument.Parse(HoswlProtocol.Hello("com.fezcode.binder", "Binder", "0.1.0", 42)).RootElement;
        Assert.Equal("hello", o.GetProperty("t").GetString());
        Assert.Equal(1, o.GetProperty("v").GetInt32());
        Assert.Equal("com.fezcode.binder", o.GetProperty("app").GetString());
        Assert.Equal("Binder", o.GetProperty("name").GetString());
        Assert.Equal(42, o.GetProperty("pid").GetInt32());
    }

    [Fact]
    public void Menu_MatchesTheProtocolShape_OnOneLine()
    {
        string line = HoswlProtocol.Menu(Sample);
        Assert.DoesNotContain('\n', line);
        var menus = JsonDocument.Parse(line).RootElement.GetProperty("menus");
        var file = menus[0];
        Assert.Equal("File", file.GetProperty("label").GetString());
        Assert.Equal("Ctrl+T", file.GetProperty("items")[0].GetProperty("key").GetString());
        Assert.True(file.GetProperty("items")[1].GetProperty("sep").GetBoolean());
        Assert.Equal("recent.0", file.GetProperty("items")[2].GetProperty("items")[0].GetProperty("id").GetString());
        var view = menus[1].GetProperty("items");
        Assert.True(view[0].GetProperty("check").GetBoolean());
        Assert.False(view[1].GetProperty("enabled").GetBoolean());
        Assert.False(view[1].TryGetProperty("check", out _)); // not checkable: no check field at all
    }

    [Fact]
    public void Menu_RejectsWhatHisashiWouldDropUsFor()
    {
        HoswlMenu[] duplicate = [new("a", "A", [new HoswlItem("x", "X"), new HoswlItem("x", "X again")])];
        Assert.Throws<ArgumentException>(() => HoswlProtocol.Menu(duplicate));
        HoswlMenu[] tooMany = [new("a", "A", Enumerable.Range(0, 513).Select(i => new HoswlItem($"i{i}", "I")).ToList())];
        Assert.Throws<ArgumentException>(() => HoswlProtocol.Menu(tooMany));
    }

    [Theory]
    [InlineData("{\"t\":\"click\",\"id\":\"file.newtab\"}", "file.newtab")]
    [InlineData("{\"t\":\"click\",\"id\":\"view.list\"}\r", "view.list")]
    [InlineData("{\"t\":\"welcome\",\"v\":1}", null)]
    [InlineData("not json", null)]
    [InlineData("{\"t\":\"click\"}", null)]
    public void Click_IsParsed_AndAnythingElseIgnored(string line, string? expected) =>
        Assert.Equal(expected, HoswlProtocol.ParseClick(line));

    [Fact]
    public void Set_And_Enable_Lines()
    {
        var set = JsonDocument.Parse(HoswlProtocol.Set("view.list", enabled: null, check: false, label: null)).RootElement;
        Assert.Equal("set", set.GetProperty("t").GetString());
        Assert.False(set.GetProperty("check").GetBoolean());
        Assert.False(set.TryGetProperty("enabled", out _));
        Assert.False(JsonDocument.Parse(HoswlProtocol.Enable(false)).RootElement.GetProperty("on").GetBoolean());
    }
}

/// <summary>Binder against a stand-in Hisashi on a private pipe name.</summary>
public class HoswlClientTests
{
    private static async Task<string> ReadLineAsync(StreamReader r) =>
        await r.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) ?? throw new EndOfStreamException();

    [Fact]
    public async Task SaysHello_SendsMenus_ReceivesClicks_AndReconnects()
    {
        string name = "hoswl-test-" + Guid.NewGuid().ToString("N");
        var clicks = new List<string>();
        var clicked = new SemaphoreSlim(0);
        using var client = new HoswlClient("com.fezcode.binder", "Binder", "0.1.0", name, retry: TimeSpan.FromMilliseconds(100));
        client.Clicked += id => { lock (clicks) clicks.Add(id); clicked.Release(); };
        client.SetMenus([new HoswlMenu("file", "File", [new HoswlItem("file.newtab", "New Tab")])]);
        client.Start();

        for (int round = 0; round < 2; round++) // the second round: Hisashi restarted, Binder comes back by itself
        {
            using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
            var reader = new StreamReader(server, Encoding.UTF8);
            var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

            Assert.Equal("hello", JsonDocument.Parse(await ReadLineAsync(reader)).RootElement.GetProperty("t").GetString());
            var menu = JsonDocument.Parse(await ReadLineAsync(reader)).RootElement;
            Assert.Equal("menu", menu.GetProperty("t").GetString());
            await writer.WriteLineAsync("{\"t\":\"welcome\",\"v\":1,\"host\":\"Hisashi\",\"ver\":\"0.5.0\"}");
            await writer.WriteLineAsync("{\"t\":\"click\",\"id\":\"file.newtab\"}");
            Assert.True(await clicked.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.True(client.Connected);
        }
        Assert.Equal(["file.newtab", "file.newtab"], clicks);
    }

    [Fact]
    public async Task Clicks_OnlyRun_ForEnabledItemsBinderSent_AndNotWhileTheMenubarIsOff()
    {
        string name = "hoswl-test-" + Guid.NewGuid().ToString("N");
        var clicks = new List<string>();
        var clicked = new SemaphoreSlim(0);
        using var client = new HoswlClient("com.fezcode.binder", "Binder", "0.1.0", name, retry: TimeSpan.FromMilliseconds(100));
        client.Clicked += id => { lock (clicks) clicks.Add(id); clicked.Release(); };
        client.SetMenus([new HoswlMenu("file", "File", [
            new HoswlItem("file.newtab", "New Tab"),
            new HoswlItem("file.trash", "Move to Bin", Enabled: false),
            new HoswlItem("file.sub", "More", Items: [new HoswlItem("file.sub.a", "A")]),
        ])]);
        client.Start();

        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var reader = new StreamReader(server, Encoding.UTF8);
        var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        await ReadLineAsync(reader); await ReadLineAsync(reader); // hello, menu
        _ = Task.Run(async () => { try { while (await reader.ReadLineAsync() is not null) { } } catch (IOException) { } catch (ObjectDisposedException) { } }); // keep reading, as Hisashi does

        foreach (var id in new[] { "edit.undo", "file.trash", "file.sub", "file.sub.a", "file.newtab" })
            await writer.WriteLineAsync($"{{\"t\":\"click\",\"id\":\"{id}\"}}");
        Assert.True(await clicked.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(await clicked.WaitAsync(TimeSpan.FromSeconds(10)));

        client.SetItem("file.trash", enabled: true, check: null, label: null); // enabled later: now allowed
        await writer.WriteLineAsync("{\"t\":\"click\",\"id\":\"file.trash\"}");
        Assert.True(await clicked.WaitAsync(TimeSpan.FromSeconds(10)));

        client.SetEnabled(false);
        await writer.WriteLineAsync("{\"t\":\"click\",\"id\":\"file.newtab\"}");
        await Task.Delay(300);
        lock (clicks) Assert.Equal(["file.sub.a", "file.newtab", "file.trash"], clicks);
    }

    [Fact]
    public async Task AnEndlessLine_DropsTheConnection_InsteadOfFillingMemory()
    {
        string name = "hoswl-test-" + Guid.NewGuid().ToString("N");
        using var client = new HoswlClient("com.fezcode.binder", "Binder", "0.1.0", name, retry: TimeSpan.FromSeconds(30));
        client.Start();
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        // The server never reads what Binder sends: queuing menus must still never block the caller (the UI thread).
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 3000; i++) client.SetMenus([new HoswlMenu("file", "File", [new HoswlItem("i" + i, "Item")])]);
        Assert.True(timer.ElapsedMilliseconds < 3000, $"SetMenus blocked for {timer.ElapsedMilliseconds} ms");
        var chunk = new byte[64 * 1024]; Array.Fill(chunk, (byte)'a');
        await Assert.ThrowsAnyAsync<IOException>(async () =>
        {
            for (int i = 0; i < 64; i++) await server.WriteAsync(chunk).AsTask().WaitAsync(TimeSpan.FromSeconds(10)); // 4 MB, no newline
        });
    }

    [Fact]
    public async Task NoHisashi_NeverThrowsOrBlocks()
    {
        using var client = new HoswlClient("com.fezcode.binder", "Binder", "0.1.0", "hoswl-test-nobody-" + Guid.NewGuid().ToString("N"), retry: TimeSpan.FromMilliseconds(50));
        client.Start();
        client.SetMenus([new HoswlMenu("file", "File", [new HoswlItem("a", "A")])]);
        client.SetItem("a", enabled: false, check: null, label: null);
        client.SetEnabled(false);
        await Task.Delay(200);
        Assert.False(client.Connected);
    }
}
