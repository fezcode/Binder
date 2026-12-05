using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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
    private StreamWriter? writer;
    private string? menuLine;
    private bool enabled = true;
    private Task? loop;

    public HoswlClient(string app, string name, string version, string pipeName = "hoswl", TimeSpan? retry = null)
    {
        (this.app, this.name, this.version, this.pipeName) = (app, name, version, pipeName);
        this.retry = retry ?? TimeSpan.FromSeconds(2);
    }

    public event Action<string>? Clicked;

    public bool Connected { get { lock (gate) return writer is not null; } }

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
        Send(line);
    }

    public void SetItem(string id, bool? enabled, bool? check, string? label) => Send(HoswlProtocol.Set(id, enabled, check, label));

    /// <summary>The user's on/off switch: off keeps the connection but shows nothing in the bar.</summary>
    public void SetEnabled(bool on)
    {
        lock (gate) enabled = on;
        Send(HoswlProtocol.Enable(on));
    }

    private void Send(string line)
    {
        lock (gate)
        {
            if (writer is null) return; // sent with the rest after the next connect
            try { writer.Write(line + "\n"); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { writer = null; }
        }
    }

    private async Task RunAsync()
    {
        var ct = stop.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(500, ct);
                var w = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                lock (gate)
                {
                    w.Write(HoswlProtocol.Hello(app, name, version, Environment.ProcessId) + "\n");
                    if (menuLine is not null) w.Write(menuLine + "\n");
                    if (!enabled) w.Write(HoswlProtocol.Enable(false) + "\n");
                    writer = w;
                }
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                while (!ct.IsCancellationRequested && await reader.ReadLineAsync(ct) is { } line)
                    if (HoswlProtocol.ParseClick(line) is { } id) Clicked?.Invoke(id);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException) { }
            finally { lock (gate) writer = null; }
            try { await Task.Delay(retry, ct); } catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose()
    {
        Send(HoswlProtocol.Bye());
        stop.Cancel();
        try { loop?.Wait(TimeSpan.FromSeconds(1)); } catch (AggregateException) { }
        stop.Dispose();
    }
}
