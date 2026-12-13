namespace Binder.Core.Operations;

/// <summary>Notices that an operation has gone quiet: no sign of life from Windows for <paramref name="limit"/>.
/// It warns once per operation.</summary>
public sealed class StallWatch(TimeSpan limit, DateTime start)
{
    private DateTime last = start;
    private bool warned;

    /// <summary>The operation did something (or is waiting for the user, which is not a stall).</summary>
    public void Beat(DateTime now) => last = now;

    public TimeSpan Quiet(DateTime now) => now - last;

    /// <summary>True once, when the operation has been quiet for the limit.</summary>
    public bool ShouldWarn(DateTime now)
    {
        if (warned || Quiet(now) < limit) return false;
        return warned = true;
    }
}

/// <summary>What a failed operation tells the user: a title, a sentence, and a line per item (the first few).</summary>
public sealed record ProblemReport(string Title, string Message, IReadOnlyList<ProblemLine> Lines, int More)
{
    public const int MaxLines = 5;

    /// <param name="pastVerb">"deleted", "moved", "copied"…</param>
    /// <param name="lockers">The programs holding a file open (<see cref="LockingPrograms.For"/>).</param>
    public static ProblemReport Build(IReadOnlyList<OpFailure> failures, string pastVerb, Func<string, IReadOnlyList<string>> lockers)
    {
        var lines = failures.Take(MaxLines).Select(f => new ProblemLine(Name(f.Path), Reason(f, lockers))).ToList();
        int more = failures.Count - lines.Count;
        if (failures.Count == 1)
            return new ProblemReport($"“{lines[0].Name}” couldn't be {pastVerb}", lines[0].Reason, [], 0);
        return new ProblemReport($"{failures.Count} items couldn't be {pastVerb}", "They were left as they are.", lines, more);
    }

    private static string Name(string path) =>
        Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path.Length > 0 ? path : "An item";

    private static string Reason(OpFailure f, Func<string, IReadOnlyList<string>> lockers)
    {
        if (!f.InUse || lockers(f.Path) is not { Count: > 0 } programs) return f.Message;
        string who = programs.Count switch
        {
            1 => programs[0],
            2 => $"{programs[0]} and {programs[1]}",
            _ => $"{programs[0]}, {programs[1]} and {programs.Count - 2} more",
        };
        return $"It's open in {who}. Close it there and try again.";
    }
}

public sealed record ProblemLine(string Name, string Reason);
