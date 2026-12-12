using System.Runtime.InteropServices;
using Guettor.Core.Library;
using Guettor.Core.Sorting;

namespace Guettor.Core.Import;

/// <summary>A card video that can be erased, with the library file that holds the same bytes.</summary>
public sealed record CardCopy(string CardPath, string LibraryPath, long Size, DateTime CardWriteTimeUtc);

/// <summary>
/// Empties the camera card once its videos are in the library. A card has no recycle bin, so a video is
/// erased only when a library file holds exactly the same bytes, compared in full: the camera restarts
/// its numbering after each wipe and its clips often have the same size, so name and size prove nothing.
/// </summary>
public static partial class CardCleaner
{
    private const int Buffer = 1 << 20;

    /// <summary>
    /// The card videos that have an identical copy in the library; the others are left out. Each library
    /// file vouches for one card video at most. Reads every byte of both sides: slow, on purpose.
    /// </summary>
    public static IReadOnlyList<CardCopy> Plan(string cardFolder, LibraryIndex index, IProgress<double>? progress = null,
        CancellationToken cancel = default)
    {
        var result = new List<CardCopy>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var videos = VideoLibrary.Videos(cardFolder).ToList();
        for (int i = 0; i < videos.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            string path = videos[i];
            try
            {
                var info = new FileInfo(path);
                if (index.Find(info.Name, info.Length) is { } copy
                    && !used.Contains(Path.GetFullPath(copy))
                    && FileState.IsComplete(path)
                    && !SameFile(path, copy)
                    && SameBytes(path, copy, cancel))
                {
                    used.Add(Path.GetFullPath(copy));
                    result.Add(new CardCopy(path, copy, info.Length, info.LastWriteTimeUtc));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // unreadable or pulled out: kept on the card
            }

            progress?.Report((i + 1.0) / videos.Count);
        }

        return result;
    }

    /// <summary>Erases the planned videos for good. Returns the number erased and the ones kept, with why.</summary>
    public static (int Erased, IReadOnlyList<(string Path, string Error)> Kept) Erase(
        IEnumerable<CardCopy> plan, IJournal journal)
    {
        int erased = 0;
        var kept = new List<(string, string)>();
        foreach (var item in plan)
        {
            try
            {
                // Checked again just before: the card may have been swapped, the copy moved or deleted.
                var card = new FileInfo(item.CardPath);
                if (!card.Exists || card.Length != item.Size || card.LastWriteTimeUtc != item.CardWriteTimeUtc)
                {
                    kept.Add((item.CardPath, "la vidéo de la carte a changé"));
                    continue;
                }

                var copy = new FileInfo(item.LibraryPath);
                if (!copy.Exists || copy.Length != item.Size)
                {
                    kept.Add((item.CardPath, "la copie n'est plus dans la bibliothèque"));
                    continue;
                }

                File.Delete(item.CardPath);
                erased++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
                or System.Security.SecurityException)
            {
                kept.Add((item.CardPath, e.Message));
                continue;
            }

            try
            {
                journal.Write("card-erase", item.CardPath, item.LibraryPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // the erase happened; only its trace is missing
            }
        }

        return (erased, kept);
    }

    private static bool SameBytes(string a, string b, CancellationToken cancel)
    {
        using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, Buffer, FileOptions.SequentialScan);
        using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, Buffer, FileOptions.SequentialScan);
        if (fa.Length != fb.Length)
        {
            return false;
        }

        var ba = new byte[Buffer];
        var bb = new byte[Buffer];
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            int na = fa.ReadAtLeast(ba, ba.Length, throwOnEndOfStream: false);
            int nb = fb.ReadAtLeast(bb, bb.Length, throwOnEndOfStream: false);
            if (na != nb || !ba.AsSpan(0, na).SequenceEqual(bb.AsSpan(0, nb)))
            {
                return false;
            }

            if (na == 0)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// True when both paths reach the same file (a junction, a link, the card folder inside the library):
    /// that "copy" would vanish with the erase.
    /// </summary>
    internal static bool SameFile(string a, string b)
    {
        if (string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (!GetFileInformationByHandle(fa.SafeFileHandle, out var ia) || !GetFileInformationByHandle(fb.SafeFileHandle, out var ib))
        {
            return true; // cannot tell: treat as the same, so nothing is erased
        }

        return ia.VolumeSerialNumber == ib.VolumeSerialNumber && ia.FileIndexHigh == ib.FileIndexHigh
            && ia.FileIndexLow == ib.FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle,
        out ByHandleFileInformation info);
}
