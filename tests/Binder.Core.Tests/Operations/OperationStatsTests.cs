using System.Globalization;
using Binder.Core.Operations;
using Xunit;

namespace Binder.Core.Tests.Operations;

public class OperationStatsTests
{
    private static readonly DateTime T0 = new(2026, 12, 13, 20, 0, 0, DateTimeKind.Utc);
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void Speed_comes_from_the_fraction_and_the_measured_size()
    {
        var s = new OperationStats(T0);
        s.Measured(10, 1_000_000_000);
        s.Update(T0.AddSeconds(1), 0.10, 1, 10, "a");
        s.Update(T0.AddSeconds(3), 0.30, 3, 10, "c");
        Assert.Equal(100_000_000, s.Speed(T0.AddSeconds(3))!.Value, 0);
        Assert.Equal(300_000_000, s.BytesDone);
    }

    [Fact]
    public void Speed_is_unknown_until_the_size_is_measured()
    {
        var s = new OperationStats(T0);
        s.Update(T0.AddSeconds(1), 0.10, 1, 10, null);
        s.Update(T0.AddSeconds(3), 0.30, 3, 10, null);
        Assert.Null(s.Speed(T0.AddSeconds(3)));
        Assert.Null(s.BytesDone);
    }

    [Fact]
    public void Speed_falls_while_nothing_is_reported()
    {
        var s = new OperationStats(T0);
        s.Measured(1, 1_000_000);
        s.Update(T0.AddSeconds(1), 0.1, 0, 1, null);
        s.Update(T0.AddSeconds(2), 0.2, 0, 1, null);
        double moving = s.Speed(T0.AddSeconds(2))!.Value;
        Assert.True(s.Speed(T0.AddSeconds(30))!.Value < moving / 5);
    }

    [Fact]
    public void Remaining_follows_the_recent_rate()
    {
        var s = new OperationStats(T0);
        s.Update(T0.AddSeconds(1), 0.10, 1, 10, null);
        s.Update(T0.AddSeconds(4), 0.40, 4, 10, null);
        // 10 % a second lately, 60 % to go.
        Assert.Equal(6, s.Remaining(T0.AddSeconds(4))!.Value.TotalSeconds, 1);
    }

    [Fact]
    public void Remaining_is_unknown_at_the_start_and_once_finished()
    {
        var s = new OperationStats(T0);
        Assert.Null(s.Remaining(T0.AddSeconds(1)));
        s.Update(T0.AddSeconds(1), 0.5, 1, 2, null);
        s.Update(T0.AddSeconds(2), 1.0, 2, 2, null);
        s.Finish(T0.AddSeconds(2));
        Assert.Null(s.Remaining(T0.AddSeconds(3)));
    }

    [Fact]
    public void Elapsed_stops_when_finished_and_average_speed_is_kept()
    {
        var s = new OperationStats(T0);
        s.Measured(2, 50_000_000);
        s.Update(T0.AddSeconds(5), 1.0, 2, 2, null);
        s.Finish(T0.AddSeconds(5));
        Assert.Equal(TimeSpan.FromSeconds(5), s.Elapsed(T0.AddMinutes(3)));
        Assert.Equal(10_000_000, s.AverageSpeed!.Value, 0);
        Assert.Null(s.Speed(T0.AddMinutes(3))); // nothing moves once it ended
    }

    [Fact]
    public void Items_left_counts_from_the_reports()
    {
        var s = new OperationStats(T0);
        s.Update(T0.AddSeconds(1), 0.25, 3, 12, "x");
        Assert.Equal(9, s.ItemsLeft);
        Assert.Equal("x", s.Current);
    }

    [Fact]
    public void History_keeps_one_point_per_tick_and_halves_past_its_limit()
    {
        var s = new OperationStats(T0);
        s.Measured(1, 1_000_000);
        for (int i = 1; i <= OperationStats.MaxHistory + 1; i++)
        {
            s.Update(T0.AddSeconds(i), Math.Min(1, i / 1000.0), 0, 1, null);
            s.Tick(T0.AddSeconds(i));
        }
        Assert.True(s.History.Count <= OperationStats.MaxHistory);
        Assert.True(s.History.Count > OperationStats.MaxHistory / 2 - 1);
        Assert.All(s.History, v => Assert.Equal(1000, v.Speed, 0)); // 0.1 % of 1 MB a second
    }

    [Fact]
    public void History_is_placed_by_how_far_it_got_and_reaches_the_end_when_done()
    {
        var s = new OperationStats(T0);
        s.Measured(1, 1_000_000);
        s.Update(T0.AddSeconds(1), 0.2, 0, 1, null); s.Tick(T0.AddSeconds(1));
        s.Update(T0.AddSeconds(2), 0.9, 0, 1, null); s.Tick(T0.AddSeconds(2));
        Assert.Equal([0.2, 0.9], s.History.Select(p => p.Fraction));
        s.Update(T0.AddSeconds(2.5), 1, 1, 1, null);
        s.Finish(T0.AddSeconds(2.5));
        Assert.Equal(1, s.History[^1].Fraction);
        Assert.Equal(s.History[^2].Speed, s.History[^1].Speed); // the line runs on to the end at its last speed
    }

    [Fact]
    public void Measure_counts_files_and_bytes_below_folders()
    {
        string root = Directory.CreateTempSubdirectory("binder-measure-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(root, "a.bin"), new byte[100]);
            Directory.CreateDirectory(Path.Combine(root, "sub", "deeper"));
            File.WriteAllBytes(Path.Combine(root, "sub", "b.bin"), new byte[200]);
            File.WriteAllBytes(Path.Combine(root, "sub", "deeper", "c.bin"), new byte[300]);
            string single = Path.Combine(root, "a.bin");

            var all = OperationStats.Measure([Path.Combine(root, "sub"), single], CancellationToken.None);
            Assert.Equal(3, all.Files);
            Assert.Equal(600, all.Bytes);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(950, "950 bytes/s")]
    [InlineData(45_200_000, "45.2 MB/s")]
    [InlineData(1_260_000_000, "1.3 GB/s")]
    public void Rate_reads_like_a_size_a_second(double bps, string expected) =>
        Assert.Equal(expected, OperationStats.Rate(bps, En));

    [Theory]
    [InlineData(4, "4 seconds")]
    [InlineData(59, "59 seconds")]
    [InlineData(72, "1 min 12 s")]
    [InlineData(3600 + 120, "1 h 2 min")]
    public void Duration_reads_plainly(int seconds, string expected) =>
        Assert.Equal(expected, OperationStats.Duration(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(1, "About 5 seconds")]
    [InlineData(20, "About 20 seconds")]
    [InlineData(95, "About 2 minutes")]
    [InlineData(4000, "About 1 hour 7 minutes")]
    public void Left_rounds_like_an_estimate(int seconds, string expected) =>
        Assert.Equal(expected, OperationStats.Left(TimeSpan.FromSeconds(seconds)));
}
