using System.Globalization;
using System.Text.RegularExpressions;

namespace Guettor.Core.Naming;

/// <summary>
/// The library's naming rule: <c>AAAA-MM-JJ_NomOriginal.ext</c>, the date being the filming day.
/// Collisions get a Windows-style suffix: <c>name (2).ext</c>.
/// </summary>
public static partial class VideoName
{
    // "-" too: sites that re-encode a video keep the date but change the separator.
    [GeneratedRegex(@"^(\d{4})-(\d{2})-(\d{2})[_-](.+)$")]
    private static partial Regex DatePrefixRegex();

    [GeneratedRegex(@"^(.*) \((\d+)\)$")]
    private static partial Regex CopySuffixRegex();

    public static string WithDate(string originalFileName, DateTime shot) =>
        shot.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "_" + originalFileName;

    /// <summary>True when the name starts with a valid <c>AAAA-MM-JJ_</c> (or <c>AAAA-MM-JJ-</c>) date.</summary>
    public static bool TryGetDate(string fileName, out DateOnly date, out string rest)
    {
        date = default;
        rest = fileName;
        var m = DatePrefixRegex().Match(fileName);
        if (!m.Success)
        {
            return false;
        }

        if (!DateOnly.TryParseExact(fileName[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
        {
            return false;
        }

        rest = m.Groups[4].Value;
        return true;
    }

    public static bool HasDate(string fileName) => TryGetDate(fileName, out _, out _);

    /// <summary>Puts <paramref name="day"/> in place of the existing date prefix.</summary>
    public static string ReplaceDate(string fileName, DateTime day) =>
        TryGetDate(fileName, out _, out string rest) ? WithDate(rest, day) : WithDate(fileName, day);

    /// <summary>
    /// The camera's own name, for telling whether two files are the same video:
    /// <c>2022-01-03_DSCF0008 (2).AVI</c> → <c>dscf0008.avi</c>.
    /// </summary>
    public static string OriginalKey(string fileName)
    {
        string name = TryGetDate(fileName, out _, out string rest) ? rest : fileName;
        string ext = Path.GetExtension(name);
        string stem = Path.GetFileNameWithoutExtension(name);
        var m = CopySuffixRegex().Match(stem);
        if (m.Success)
        {
            stem = m.Groups[1].Value;
        }

        return (stem + ext).ToLowerInvariant();
    }

    /// <summary>
    /// <paramref name="desiredPath"/> if it is free, else the first free <c>name (n).ext</c>.
    /// </summary>
    public static string FreePath(string desiredPath, Func<string, bool>? exists = null)
    {
        exists ??= p => File.Exists(p) || Directory.Exists(p);
        if (!exists(desiredPath))
        {
            return desiredPath;
        }

        string dir = Path.GetDirectoryName(desiredPath) ?? "";
        string stem = Path.GetFileNameWithoutExtension(desiredPath);
        string ext = Path.GetExtension(desiredPath);
        var m = CopySuffixRegex().Match(stem);
        int n = 2;
        if (m.Success && int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int k)
            && k < int.MaxValue)
        {
            stem = m.Groups[1].Value;
            n = k + 1;
        }

        while (true)
        {
            string candidate = Path.Combine(dir, $"{stem} ({n}){ext}");
            if (!exists(candidate))
            {
                return candidate;
            }

            n++;
        }
    }
}
