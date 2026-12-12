using System.Text.Json;
using System.Text.Json.Serialization;
using Guettor.Core.Media;

namespace Guettor.Core.Settings;

public sealed record AdjustPreset(string Name, ImageAdjust Adjust);

/// <summary>Everything the user can set. Stored as JSON in <c>%LOCALAPPDATA%\Guettor\settings.json</c>.</summary>
public sealed record GuettorSettings
{
    public string Root { get; init; } = @"D:\Camera chasse";
    public string InboxName { get; init; } = Library.VideoLibrary.DefaultInbox;
    public string ExportName { get; init; } = Library.VideoLibrary.DefaultExport;

    /// <summary>Card folder used when no card is detected automatically.</summary>
    public string CardFolder { get; init; } = @"E:\DCIM\100MEDIA";

    /// <summary>Playback speed a video starts at in the sorter.</summary>
    public double PlaybackRate { get; init; } = 2.0;

    /// <summary>Sound off by default: the camera mostly records wind.</summary>
    public bool Muted { get; init; } = true;

    /// <summary>Category name → key (a digit or a letter). Filled on first run, then kept stable.</summary>
    public Dictionary<string, string> Shortcuts { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public List<AdjustPreset> Presets { get; init; } =
    [
        new("Nuit", new ImageAdjust(10, 20, 1.8)),
        new("Nuit+", new ImageAdjust(20, 35, 2.6)),
    ];

    /// <summary>Full path of ffmpeg.exe; empty = look next to the app, then in PATH.</summary>
    public string FfmpegPath { get; init; } = "";
}

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string FilePath => path;

    public GuettorSettings Load()
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<GuettorSettings>(File.ReadAllText(path), Options);
                if (loaded is not null)
                {
                    return loaded with
                    {
                        Shortcuts = new Dictionary<string, string>(loaded.Shortcuts, StringComparer.OrdinalIgnoreCase),
                    };
                }
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // A broken file must not stop the app: start from defaults (the file is rewritten on next save).
        }

        return new GuettorSettings();
    }

    public void Save(GuettorSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, path, overwrite: true);
    }
}
