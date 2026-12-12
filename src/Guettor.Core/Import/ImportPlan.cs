using Guettor.Core.Library;
using Guettor.Core.Media;
using Guettor.Core.Naming;

namespace Guettor.Core.Import;

public enum ImportState
{
    /// <summary>Not in the library yet: will be copied.</summary>
    New,

    /// <summary>The same video (camera name and size) is already somewhere in the library.</summary>
    AlreadyImported,

    /// <summary>Still being written by another program: left for a later import.</summary>
    Busy,
}

public sealed record ImportItem(
    string SourcePath,
    long Size,
    ShotTime Shot,
    TimeSpan? Duration,
    string TargetName,
    ImportState State,
    string? ExistingPath)
{
    public string SourceName => Path.GetFileName(SourcePath);
}

/// <summary>Which videos of the library exist, keyed by the camera's own name and the size.</summary>
public sealed class LibraryIndex
{
    private readonly Dictionary<(string Key, long Size), string> entries = [];

    public static LibraryIndex Build(VideoLibrary library) => Build(library.AllVideos());

    public static LibraryIndex Build(IEnumerable<string> files)
    {
        var index = new LibraryIndex();
        foreach (string f in files)
        {
            index.Add(f);
        }

        return index;
    }

    public void Add(string path)
    {
        try
        {
            long size = new FileInfo(path).Length;
            entries.TryAdd((VideoName.OriginalKey(Path.GetFileName(path)), size), path);
        }
        catch (IOException)
        {
            // vanished meanwhile
        }
    }

    /// <summary>
    /// The library file holding the same video, if any. The camera restarts at DSCF0001 each time the card
    /// is emptied and its clock has been reset before, so the name alone is not enough: the size must match.
    /// </summary>
    public string? Find(string fileName, long size) =>
        entries.GetValueOrDefault((VideoName.OriginalKey(fileName), size));
}

public static class ImportPlanner
{
    /// <summary>
    /// Lists the videos of <paramref name="sourceFolder"/> with the name each will get.
    /// <paramref name="clockOffset"/> fixes a camera whose clock was wrong (added to the filming time).
    /// </summary>
    public static IReadOnlyList<ImportItem> Plan(string sourceFolder, LibraryIndex index, TimeSpan clockOffset)
    {
        var items = new List<ImportItem>();
        foreach (string path in VideoLibrary.Videos(sourceFolder))
        {
            long size;
            try
            {
                size = new FileInfo(path).Length;
            }
            catch (IOException)
            {
                continue;
            }

            var header = AviHeader.Read(path);
            var shot = ShotTime.From(header, path).Shift(clockOffset);
            string target = VideoName.HasDate(Path.GetFileName(path))
                ? Path.GetFileName(path)
                : VideoName.WithDate(Path.GetFileName(path), shot.Value);
            string? existing = index.Find(Path.GetFileName(path), size);
            var state = existing is not null ? ImportState.AlreadyImported
                : !FileState.IsComplete(path) ? ImportState.Busy
                : ImportState.New;
            items.Add(new ImportItem(path, size, shot, header.Duration, target, state, existing));
        }

        return items.OrderBy(i => i.Shot.Value).ThenBy(i => i.SourceName, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
