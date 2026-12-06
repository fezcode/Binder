using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Binder.Core.Polish;

/// <summary>A menu item for Hisashi's menubar (hoswl). <paramref name="Items"/> makes it a submenu header.</summary>
/// <param name="Check">Null: not checkable; otherwise checkable with this state.</param>
public sealed record HoswlItem(string Id, string Label, string? Key = null, bool Enabled = true, bool? Check = null,
    IReadOnlyList<HoswlItem>? Items = null, bool IsSeparator = false)
{
    public static HoswlItem Separator { get; } = new("", "", IsSeparator: true);
}

public sealed record HoswlMenu(string Id, string Label, IReadOnlyList<HoswlItem> Items);

/// <summary>
/// The lines of the hoswl protocol (Hisashi OS Window Layer, version 1): NDJSON over <c>\\.\pipe\hoswl</c>.
/// Menus are checked here against the limits Hisashi drops a client for (unique ids, 512 items, 8 levels).
/// </summary>
public static class HoswlProtocol
{
    public const int Version = 1, MaxItems = 512, MaxDepth = 8;

    public static string Hello(string app, string name, string version, int pid) =>
        Line(new JsonObject { ["t"] = "hello", ["v"] = Version, ["app"] = app, ["name"] = name, ["ver"] = version, ["pid"] = pid });

    public static string Menu(IReadOnlyList<HoswlMenu> menus)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        var array = new JsonArray();
        foreach (var m in menus)
        {
            Claim(m.Id);
            array.Add(new JsonObject { ["id"] = m.Id, ["label"] = m.Label, ["items"] = Items(m.Items, 1) });
        }
        return Line(new JsonObject { ["t"] = "menu", ["menus"] = array });

        void Claim(string id)
        {
            if (!ids.Add(id)) throw new ArgumentException($"Menu id \"{id}\" is used twice.");
        }
        JsonArray Items(IReadOnlyList<HoswlItem> items, int depth)
        {
            if (depth > MaxDepth) throw new ArgumentException($"Menus can be at most {MaxDepth} levels deep.");
            var a = new JsonArray();
            foreach (var item in items)
            {
                if (++count > MaxItems) throw new ArgumentException($"Menus can hold at most {MaxItems} items.");
                if (item.IsSeparator) { a.Add(new JsonObject { ["sep"] = true }); continue; }
                Claim(item.Id);
                var o = new JsonObject { ["id"] = item.Id, ["label"] = item.Label };
                if (item.Key is { Length: > 0 } key) o["key"] = key;
                if (!item.Enabled) o["enabled"] = false;
                if (item.Check is { } check) o["check"] = check;
                if (item.Items is { } sub) o["items"] = Items(sub, depth + 1);
                a.Add(o);
            }
            return a;
        }
    }

    public static string Set(string id, bool? enabled, bool? check, string? label)
    {
        var o = new JsonObject { ["t"] = "set", ["id"] = id };
        if (enabled is { } e) o["enabled"] = e;
        if (check is { } c) o["check"] = c;
        if (label is not null) o["label"] = label;
        return Line(o);
    }

    public static string Enable(bool on) => Line(new JsonObject { ["t"] = "enable", ["on"] = on });

    public static string Bye() => Line(new JsonObject { ["t"] = "bye" });

    /// <summary>The item id of a <c>click</c> line; null for anything else (welcome, unknown types, garbage).</summary>
    public static string? ParseClick(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line.TrimEnd('\r'));
            var root = doc.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("t", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "click"
                && root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? id.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static string Line(JsonObject o) => o.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
}

/// <summary>
/// Binder as a hoswl client: puts its menus into Hisashi's menubar and hears clicks. Never blocks the caller and
/// never throws: without Hisashi it quietly retries every couple of seconds, and after a reconnect it says hello and
/// sends the current menus again. <see cref="Clicked"/> is raised on a background thread.
/// </summary>
public sealed class HoswlClient : IDisposable
{
    private readonly string app, name, version, pipeName;
    private readonly TimeSpan retry;
    private readonly object gate = new();
    private readonly CancellationTokenSource stop = new();
    // Lines waiting to be written by the connection's writer task. Callers (the UI thread) only queue: a write never
    // blocks them, even when the other end is slow or never reads. Full means a stuck peer; old lines are dropped and
    // everything that matters (hello, menus, enabled) is sent again on the next connection.
    private Channel<string>? outbox;
    private Task? writer; // the current connection's writer task
    private string? menuLine;
    private bool enabled = true;
    // Ids of the enabled, clickable items Binder sent last. A click for anything else is ignored: whatever is on the
    // other end of the pipe can only press what the bar actually shows.
    private readonly HashSet<string> clickable = new(StringComparer.Ordinal);
    // Guards clickable and clickEnabled only. Never the write gate: a write can block while the other end is slow
    // to read, and the reading loop must still be able to check a click.
    private readonly object clickGate = new();
    private bool clickEnabled = true;
    /// <summary>Longest line accepted from the server; Hisashi's are tiny, so anything longer is a broken peer.</summary>
    public const int MaxLine = 64 * 1024;
    private Task? loop;

    public HoswlClient(string app, string name, string version, string pipeName = "hoswl", TimeSpan? retry = null)
    {
        (this.app, this.name, this.version, this.pipeName) = (app, name, version, pipeName);
        this.retry = retry ?? TimeSpan.FromSeconds(2);
    }

    public event Action<string>? Clicked;

    public bool Connected { get { lock (gate) return outbox is not null; } }

    public void Start() => loop ??= Task.Run(RunAsync);

    /// <summary>Replaces every menu (sent now if connected, and again after every reconnect).</summary>
    public void SetMenus(IReadOnlyList<HoswlMenu> menus)
    {
        string line = HoswlProtocol.Menu(menus);
        lock (gate)
        {
            if (line == menuLine) return;
            menuLine = line;
        }
        lock (clickGate)
        {
            clickable.Clear();
            foreach (var menu in menus) AddClickable(menu.Items);
        }
        Send(line);
    }

    public void SetItem(string id, bool? enabled, bool? check, string? label)
    {
        if (enabled is { } on)
            lock (clickGate)
            {
                if (on) clickable.Add(id); else clickable.Remove(id);
            }
        Send(HoswlProtocol.Set(id, enabled, check, label));
    }

    private void AddClickable(IReadOnlyList<HoswlItem> items)
    {
        foreach (var item in items)
        {
            if (item.IsSeparator) continue;
            if (item.Items is { } sub) AddClickable(sub); // a submenu header only opens its submenu
            else if (item.Enabled) clickable.Add(item.Id);
        }
    }

    private bool Accepts(string id)
    {
        lock (clickGate) return clickEnabled && clickable.Contains(id);
    }

    /// <summary>The user's on/off switch: off keeps the connection but shows nothing in the bar.</summary>
    public void SetEnabled(bool on)
    {
        lock (gate) enabled = on;
        lock (clickGate) clickEnabled = on;
        Send(HoswlProtocol.Enable(on));
    }

    private void Send(string line)
    {
        lock (gate) outbox?.Writer.TryWrite(line); // not connected: sent with the rest after the next connect
    }

    private async Task RunAsync()
    {
        var ct = stop.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // CurrentUserOnly: the server must run as this user (the pipe namespace is shared by everyone on the
                // PC, so another account could create "hoswl" first). Identification: a server can learn who
                // connected but never act as this user.
                using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, System.Security.Principal.TokenImpersonationLevel.Identification);
                await pipe.ConnectAsync(500, ct);
                var box = Channel.CreateBounded<string>(new BoundedChannelOptions(1024) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
                lock (gate)
                {
                    box.Writer.TryWrite(HoswlProtocol.Hello(app, name, version, Environment.ProcessId));
                    if (menuLine is not null) box.Writer.TryWrite(menuLine);
                    if (!enabled) box.Writer.TryWrite(HoswlProtocol.Enable(false));
                    outbox = box;
                }
                var w = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                var writing = Task.Run(async () =>
                {
                    try { await foreach (var l in box.Reader.ReadAllAsync(ct)) await w.WriteAsync((l + "\n").AsMemory(), ct); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException) { }
                });
                lock (gate) writer = writing;
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                while (!ct.IsCancellationRequested && await ReadLineAsync(reader, ct) is { } line)
                    if (HoswlProtocol.ParseClick(line) is { } id && Accepts(id)) Clicked?.Invoke(id);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException) { }
            finally
            {
                lock (gate)
                {
                    outbox?.Writer.TryComplete();
                    outbox = null;
                }
            }
            try { await Task.Delay(retry, ct); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>One line, or null at the end; a line longer than <see cref="MaxLine"/> drops the connection.</summary>
    private static async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken ct)
    {
        var line = new StringBuilder();
        var one = new char[1];
        while (true)
        {
            if (await reader.ReadAsync(one.AsMemory(), ct) == 0) return line.Length > 0 ? line.ToString() : null;
            if (one[0] == '\n') return line.ToString().TrimEnd('\r');
            if (line.Length >= MaxLine) throw new IOException("hoswl: line too long");
            line.Append(one[0]);
        }
    }

    public void Dispose()
    {
        // Say bye (Hisashi drops Binder's menus at once) and give the writer a moment to send it.
        Task? sending;
        lock (gate)
        {
            outbox?.Writer.TryWrite(HoswlProtocol.Bye());
            outbox?.Writer.TryComplete();
            sending = writer;
        }
        try { sending?.Wait(TimeSpan.FromMilliseconds(300)); } catch (AggregateException) { }
        stop.Cancel();
        try { loop?.Wait(TimeSpan.FromSeconds(1)); } catch (AggregateException) { }
        stop.Dispose();
    }
}
