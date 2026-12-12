using Guettor.Core.Library;
using Guettor.Core.Sorting;

namespace Guettor.Core.Import;

/// <summary>A card video that can be erased, with the library file that holds the same video.</summary>
public sealed record CardCopy(string CardPath, string LibraryPath, long Size);

/// <summary>
/// Empties the camera card once its videos are in the library. A card has no recycle bin, so a video is
/// erased only when the library holds a copy with the same camera name, the same size and the same bytes
/// at the start and at the end of the file.
/// </summary>
public static class CardCleaner
{
    private const int Probe = 64 * 1024;

    /// <summary>The card videos that have a checked copy in the library; the others are left out.</summary>
    public static IReadOnlyList<CardCopy> Plan(string cardFolder, LibraryIndex index)
    {
        string card = Path.GetFullPath(cardFolder);
        var result = new List<CardCopy>();
        foreach (string path in VideoLibrary.Videos(cardFolder))
        {
            try
            {
                long size = new FileInfo(path).Length;
                if (index.Find(Path.GetFileName(path), size) is not { } copy
                    || IsInside(Path.GetFullPath(copy), card)
                    || !FileState.IsComplete(path)
                    || !SameEnds(path, copy, size))
                {
                    continue;
                }

                result.Add(new CardCopy(path, copy, size));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // unreadable or pulled out: kept on the card
            }
        }

        return result;
    }

    /// <summary>Erases the planned videos for good. Returns the number erased and the failures.</summary>
    public static (int Erased, IReadOnlyList<(string Path, string Error)> Failed) Erase(
        IEnumerable<CardCopy> plan, IJournal journal)
    {
        int erased = 0;
        var failed = new List<(string, string)>();
        foreach (var item in plan)
        {
            try
            {
                // Checked again just before: the library copy may have been moved or deleted meanwhile.
                if (!File.Exists(item.LibraryPath) || new FileInfo(item.LibraryPath).Length != item.Size)
                {
                    failed.Add((item.CardPath, "la copie n'est plus dans la bibliothèque"));
                    continue;
                }

                File.Delete(item.CardPath);
                journal.Write("card-erase", item.CardPath, item.LibraryPath);
                erased++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((item.CardPath, e.Message));
            }
        }

        return (erased, failed);
    }

    private static bool IsInside(string path, string folder) =>
        path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool SameEnds(string a, string b, long size)
    {
        using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fb.Length != size)
        {
            return false;
        }

        return SameAt(fa, fb, 0, size) && SameAt(fa, fb, Math.Max(0, size - Probe), size);
    }

    private static bool SameAt(FileStream fa, FileStream fb, long offset, long size)
    {
        int length = (int)Math.Min(Probe, size - offset);
        var ba = new byte[length];
        var bb = new byte[length];
        fa.Position = offset;
        fb.Position = offset;
        fa.ReadExactly(ba);
        fb.ReadExactly(bb);
        return ba.AsSpan().SequenceEqual(bb);
    }
}
