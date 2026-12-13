using System.Globalization;
using Binder.Core.Formatting;

namespace Binder.Core.Operations;

/// <summary>What was measured before an operation: the files below its items and their total size.</summary>
public readonly record struct Measurement(int Files, long Bytes);

/// <summary>A point on the speed graph: how far the operation had got (0–1) and its speed then (bytes a second).</summary>
public readonly record struct SpeedPoint(double Fraction, double Speed);

/// <summary>
/// The numbers behind an operation's details: time elapsed and left, speed (now and on average) and its history for
/// the graph, items left. Windows reports only a fraction done and the item it is on, so bytes come from that fraction
/// and the size measured up front (<see cref="Measure"/>); without a measurement speed is unknown, time left is not.
/// Not thread-safe: fed and read on one thread.
/// </summary>
public sealed class OperationStats(DateTime started)
{
    /// <summary>Points the speed history keeps; past it, neighbouring points are merged.</summary>
    public const int MaxHistory = 300;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    private readonly List<(DateTime At, double Fraction)> samples = [(started, 0)];
    private readonly List<SpeedPoint> history = [];

    public DateTime Started { get; } = started;
    public DateTime? Finished { get; private set; }
    public int? Files { get; private set; }
    public long? Bytes { get; private set; }
    /// <summary>0–1, or -1 until Windows first reports.</summary>
    public double Fraction { get; private set; } = -1;
    public int DoneItems { get; private set; }
    public int TotalItems { get; private set; }
    public string? Current { get; private set; }
    /// <summary>The speed as it went, oldest first, placed by how far it had got (a graph's x is "% complete", as in
    /// Explorer, so the line reaches the right edge when it is done).</summary>
    public IReadOnlyList<SpeedPoint> History => history;

    public int ItemsLeft => Math.Max(0, TotalItems - DoneItems);
    public long? BytesDone => Bytes is { } b && Fraction >= 0 ? (long)(b * Fraction) : null;

    public void Measured(int files, long bytes)
    {
        Files = files;
        Bytes = bytes;
    }

    public void Update(DateTime now, double fraction, int doneItems, int totalItems, string? current)
    {
        if (Finished is not null) return;
        Fraction = Math.Clamp(fraction, 0, 1);
        DoneItems = doneItems;
        TotalItems = totalItems;
        if (!string.IsNullOrEmpty(current)) Current = current;
        samples.Add((now, Fraction));
        // Only the window (and the sample just before it) is ever read.
        int keep = samples.FindLastIndex(s => s.At <= now - Window);
        if (keep > 0) samples.RemoveRange(0, keep);
    }

    public void Finish(DateTime now)
    {
        if (Finished is not null) return;
        Finished = now;
        // The line runs on to where it stopped, at its last speed.
        if (history.Count > 0 && Fraction > history[^1].Fraction) history.Add(new SpeedPoint(Fraction, history[^1].Speed));
    }

    public TimeSpan Elapsed(DateTime now) => (Finished ?? now) - Started;

    /// <summary>Fraction a second over the last few seconds (counting the silence since the last report).</summary>
    private double? Rate(DateTime now)
    {
        if (Finished is not null || Fraction < 0) return null;
        var last = samples[^1];
        int b = samples.FindLastIndex(s => s.At <= now - Window);
        var start = b >= 0 ? samples[b] : samples[0];
        double seconds = (now - start.At).TotalSeconds;
        return seconds <= 0.2 ? null : Math.Max(0, last.Fraction - start.Fraction) / seconds;
    }

    /// <summary>Bytes a second right now; null before the size is known or once it ended.</summary>
    public double? Speed(DateTime now) => Bytes is { } b && Rate(now) is { } r ? r * b : null;

    /// <summary>Bytes a second over the whole operation, once it ended.</summary>
    public double? AverageSpeed => Finished is { } end && BytesDone is { } done && (end - Started).TotalSeconds > 0
        ? done / (end - Started).TotalSeconds : null;

    public TimeSpan? Remaining(DateTime now)
    {
        if (Rate(now) is not { } r || r <= 0 || Fraction >= 1 || Elapsed(now) < TimeSpan.FromSeconds(1)) return null;
        return TimeSpan.FromSeconds((1 - Fraction) / r);
    }

    /// <summary>Once a second while it runs: adds the current speed to the history.</summary>
    public void Tick(DateTime now)
    {
        if (Finished is not null) return;
        if (Fraction < 0 || Speed(now) is not { } speed) return;
        history.Add(new SpeedPoint(Fraction, speed));
        if (history.Count <= MaxHistory) return;
        var merged = new List<SpeedPoint>(history.Count / 2 + 1);
        for (int i = 0; i + 1 < history.Count; i += 2)
            merged.Add(new SpeedPoint((history[i].Fraction + history[i + 1].Fraction) / 2, (history[i].Speed + history[i + 1].Speed) / 2));
        if (history.Count % 2 == 1) merged.Add(history[^1]);
        history.Clear();
        history.AddRange(merged);
    }

    /// <summary>Files and bytes below these items (links aren't followed; what can't be read is skipped).</summary>
    public static Measurement Measure(IEnumerable<string> paths, CancellationToken ct)
    {
        int files = 0;
        long bytes = 0;
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false };
        var pending = new Stack<DirectoryInfo>();
        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path)) { files++; bytes += new FileInfo(path).Length; }
                else if (Directory.Exists(path)) pending.Push(new DirectoryInfo(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            try
            {
                foreach (var info in dir.EnumerateFileSystemInfos("*", options))
                {
                    if (info is FileInfo f) { files++; bytes += f.Length; }
                    else if (info is DirectoryInfo sub && !Places.FileSearch.IsLink(sub)) pending.Push(sub);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return new Measurement(files, bytes);
    }

    public static string Rate(double bytesPerSecond, CultureInfo c) => SizeFormatter.Item((long)bytesPerSecond, false, c) + "/s";

    /// <summary>A time taken: "4 seconds", "1 min 12 s", "1 h 2 min".</summary>
    public static string Duration(TimeSpan t)
    {
        int s = (int)Math.Round(t.TotalSeconds);
        if (s < 60) return s == 1 ? "1 second" : $"{s} seconds";
        if (s < 3600) return $"{s / 60} min {s % 60} s";
        return $"{s / 3600} h {s / 60 % 60} min";
    }

    /// <summary>A time left, rounded up the way an estimate is read: "About 20 seconds", "About 2 minutes".</summary>
    public static string Left(TimeSpan t)
    {
        double s = t.TotalSeconds;
        if (s < 60) return $"About {Math.Max(5, (int)Math.Ceiling(s / 5) * 5)} seconds";
        int m = (int)Math.Ceiling(s / 60);
        if (m < 60) return m == 1 ? "About 1 minute" : $"About {m} minutes";
        int h = m / 60, rest = m % 60;
        return $"About {h} hour{(h == 1 ? "" : "s")}{(rest > 0 ? $" {rest} minute{(rest == 1 ? "" : "s")}" : "")}";
    }
}
