using System.Security.Cryptography;
using System.Text;

namespace Guettor.Core.Media;

/// <summary>
/// One JPEG per video (the frame at 2 s, 400 px wide), cached on disk under a key made of the path, size
/// and last-write time, so a moved or rewritten file gets a fresh one. At most four ffmpeg at once.
/// </summary>
public sealed class ThumbnailCache(string folder, Ffmpeg ffmpeg, int width = 400)
{
    private readonly SemaphoreSlim slots = new(4);

    public string Folder => folder;

    public string PathFor(string video)
    {
        var info = new FileInfo(video);
        string key = $"{info.FullName.ToLowerInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{width}";
        string hash = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(folder, hash[..2], hash + ".jpg");
    }

    /// <summary>The thumbnail's path, generating it if needed; null if ffmpeg could not make one.</summary>
    public async Task<string?> GetAsync(string video, CancellationToken cancel = default)
    {
        string target;
        try
        {
            target = PathFor(video);
        }
        catch (IOException)
        {
            return null;
        }

        if (File.Exists(target))
        {
            return target;
        }

        await slots.WaitAsync(cancel);
        string? temp = null;
        try
        {
            if (File.Exists(target))
            {
                return target;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            temp = $"{target}.{Guid.NewGuid():N}.tmp.jpg";
            var duration = AviHeader.Read(video).Duration;
            var at = duration is { } d && d < TimeSpan.FromSeconds(4) ? d / 2 : TimeSpan.FromSeconds(2);
            await ffmpeg.RunAsync(FfmpegArgs.Frame(video, at, temp, width, quality: 4), cancel: cancel);
            File.Move(temp, target, overwrite: true);
            return target;
        }
        catch (Exception e) when (e is FfmpegException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            slots.Release();
            if (temp is not null && File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
