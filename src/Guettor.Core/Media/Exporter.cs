using Guettor.Core.Naming;
using Guettor.Core.Sorting;

namespace Guettor.Core.Media;

/// <summary>
/// Exports to MP4 without ever overwriting: ffmpeg writes a <c>.part</c> file next to a free name, which is
/// renamed only when ffmpeg succeeded. A failed or cancelled export leaves nothing behind.
/// </summary>
public sealed class Exporter(Ffmpeg ffmpeg, IJournal journal)
{
    /// <summary>Runs the export; returns the final path (the wanted one, or <c>name (2).mp4</c> if taken).</summary>
    public async Task<string> RunAsync(ExportOptions options, IProgress<double>? progress = null,
        CancellationToken cancel = default)
    {
        if (options.Start is { } s && options.End is { } e && e <= s)
        {
            throw new FfmpegException("La fin du passage doit être après son début.");
        }

        var duration = AviHeader.Read(options.Source).Duration;
        var length = (options.End ?? duration) - (options.Start ?? TimeSpan.Zero);
        string folder = Path.GetDirectoryName(Path.GetFullPath(options.Output))!;
        Directory.CreateDirectory(folder);
        string target = VideoName.FreePath(options.Output);
        string part = VideoName.FreePath(target + ".part");
        try
        {
            await ffmpeg.RunAsync(FfmpegArgs.Export(options with { Output = part }), length, progress, cancel);
            target = VideoName.FreePath(target); // another export may have taken the name meanwhile
            File.Move(part, target);
            journal.Write("export", options.Source, target);
            return target;
        }
        finally
        {
            if (File.Exists(part))
            {
                try
                {
                    File.Delete(part);
                }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
