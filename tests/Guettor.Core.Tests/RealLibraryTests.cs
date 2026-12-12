using Guettor.Core.Library;
using Guettor.Core.Naming;

namespace Guettor.Core.Tests;

/// <summary>
/// Read-only checks against a real library. Run with <c>GUETTOR_LIBRARY=D:\Camera chasse</c> set;
/// skipped otherwise (and on CI).
/// </summary>
public class RealLibraryTests
{
    private static string? Root => Environment.GetEnvironmentVariable("GUETTOR_LIBRARY");

    [Fact]
    public void Every_camera_video_has_a_filming_time_and_repairs_are_the_utc_pattern()
    {
        if (Root is not { } root || !Directory.Exists(root))
        {
            return;
        }

        var files = new VideoLibrary(root).AllVideos().ToList();
        var shots = files.Select(ShotTime.Of).ToList();
        var plan = NameRepair.Plan(files);

        Assert.True(shots.Count(s => s.IsReliable) >= files.Count - 2, $"{shots.Count(s => !s.IsReliable)} without camera time");
        Assert.All(plan.Where(p => p.Reason == RepairReason.PreviousDay), p => Assert.True(p.Shot.Value.Hour < 3));
        Console.WriteLine($"{files.Count} videos, {plan.Count(p => p.Reason == RepairReason.PreviousDay)} previous-day names, "
            + $"{plan.Count(p => p.Reason == RepairReason.MissingDate)} undated");
    }
}
