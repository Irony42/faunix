using System.Buffers.Binary;
using System.Text;

namespace Guettor.Core.Media;

/// <summary>What the start of an AVI file tells us without decoding anything.</summary>
/// <param name="ShotTime">When filming started, on the camera's clock (local wall time, no time zone).</param>
/// <param name="Duration">Length computed from the main header (frames × frame time).</param>
public sealed record AviHeaderInfo(DateTime? ShotTime, TimeSpan? Duration, int? Width, int? Height)
{
    public static readonly AviHeaderInfo Empty = new(null, null, null, null);
}

/// <summary>
/// Reads the header of the camera's AVI files.
/// <para>
/// The filming time is not in any standard place (no IDIT or INFO chunk, file dates are unreliable).
/// The camera's chip (Jeilin) writes a private block in the video stream's <c>strd</c> chunk: right
/// after the text <c>"Jeilin  CDVR"</c> come six bytes, year - 2000, month, day, hour, minute, second
/// of the start of the shot, on the camera's clock. Checked on 562 of the 563 videos of the library;
/// the odd one had been re-encoded by a web tool.
/// </para>
/// </summary>
public static class AviHeader
{
    /// <summary>The header lives before the movi list; 64 KB covers it with room to spare.</summary>
    public const int BytesToRead = 64 * 1024;

    private static readonly byte[] JeilinSignature = Encoding.ASCII.GetBytes("Jeilin  CDVR");
    private static readonly byte[] Riff = Encoding.ASCII.GetBytes("RIFF");
    private static readonly byte[] Avi = Encoding.ASCII.GetBytes("AVI ");
    private static readonly byte[] Avih = Encoding.ASCII.GetBytes("avih");
    private static readonly byte[] Movi = Encoding.ASCII.GetBytes("movi");

    public static AviHeaderInfo Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.None);
            var buffer = new byte[BytesToRead];
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return Parse(buffer.AsSpan(0, read));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return AviHeaderInfo.Empty;
        }
    }

    public static AviHeaderInfo Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12 || !data[..4].SequenceEqual(Riff) || !data.Slice(8, 4).SequenceEqual(Avi))
        {
            return AviHeaderInfo.Empty;
        }

        // Only look at the header: the compressed frames could contain the bytes by chance.
        int movi = data.IndexOf(Movi);
        var header = movi > 0 ? data[..movi] : data;

        return new AviHeaderInfo(ReadShotTime(header), ReadDuration(header, out int? w, out int? h), w, h);
    }

    private static DateTime? ReadShotTime(ReadOnlySpan<byte> header)
    {
        int at = header.IndexOf(JeilinSignature);
        if (at < 0 || at + JeilinSignature.Length + 6 > header.Length)
        {
            return null;
        }

        var b = header.Slice(at + JeilinSignature.Length, 6);
        int year = 2000 + b[0], month = b[1], day = b[2], hour = b[3], minute = b[4], second = b[5];
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)
            || hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
    }

    private static TimeSpan? ReadDuration(ReadOnlySpan<byte> header, out int? width, out int? height)
    {
        width = height = null;
        int at = header.IndexOf(Avih);
        // avih: fourcc, size, then dwMicroSecPerFrame(0) ... dwTotalFrames(16) ... dwWidth(32) dwHeight(36).
        if (at < 0 || at + 8 + 40 > header.Length)
        {
            return null;
        }

        var body = header.Slice(at + 8, 40);
        uint microSecondsPerFrame = BinaryPrimitives.ReadUInt32LittleEndian(body);
        uint totalFrames = BinaryPrimitives.ReadUInt32LittleEndian(body[16..]);
        width = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[32..]);
        height = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[36..]);
        if (microSecondsPerFrame == 0 || totalFrames == 0)
        {
            return null; // header not finalised yet (file still being written)
        }

        long ticks = (long)microSecondsPerFrame * totalFrames * 10;
        return TimeSpan.FromMilliseconds(Math.Round(TimeSpan.FromTicks(ticks).TotalMilliseconds));
    }
}
