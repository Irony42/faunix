using Guettor.Core.Library;
using Guettor.Core.Sorting;

namespace Guettor.Core.Naming;

public enum RepairReason
{
    /// <summary>The name has no date yet (copied by hand, never renamed).</summary>
    MissingDate,

    /// <summary>
    /// Filmed between midnight and 3 a.m. but named after the previous day: the old renaming tool
    /// converted the time to UTC, one or two hours behind French time.
    /// </summary>
    PreviousDay,
}

public sealed record RepairItem(string Path, string NewName, RepairReason Reason, ShotTime Shot)
{
    public string OldName => System.IO.Path.GetFileName(Path);
}

/// <summary>Finds names to fix in the library, and fixes them on request.</summary>
public static class NameRepair
{
    public static IReadOnlyList<RepairItem> Plan(IEnumerable<string> files)
    {
        var items = new List<RepairItem>();
        foreach (string path in files)
        {
            string name = System.IO.Path.GetFileName(path);
            if (VideoName.TryGetDate(name, out var named, out _))
            {
                var shot = ShotTime.Of(path);
                // Only the exact pattern of the UTC bug, and only from the camera's own clock: a name may
                // legitimately differ from the camera date when the clock was corrected at import.
                if (shot.IsReliable && shot.Value.Hour < 3
                    && named == DateOnly.FromDateTime(shot.Value).AddDays(-1))
                {
                    items.Add(new RepairItem(path, VideoName.ReplaceDate(name, shot.Value), RepairReason.PreviousDay, shot));
                }
            }
            else if (FileState.IsComplete(path))
            {
                var shot = ShotTime.Of(path);
                items.Add(new RepairItem(path, VideoName.WithDate(name, shot.Value), RepairReason.MissingDate, shot));
            }
        }

        return items.OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Renames each item (with a free name if taken); returns the new paths.</summary>
    public static IReadOnlyList<string> Apply(IEnumerable<RepairItem> items, IJournal journal)
    {
        var renamed = new List<string>();
        foreach (var item in items)
        {
            if (!File.Exists(item.Path))
            {
                continue;
            }

            string target = VideoName.FreePath(System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(item.Path)!, item.NewName));
            File.Move(item.Path, target);
            journal.Write("rename", item.Path, target);
            renamed.Add(target);
        }

        return renamed;
    }
}
