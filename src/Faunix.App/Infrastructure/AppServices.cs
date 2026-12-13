using System.IO;
using Faunix.Core.Library;
using Faunix.Core.Media;
using Faunix.Core.Settings;
using Faunix.Core.Sorting;

namespace Faunix.App.Infrastructure;

/// <summary>The app's long-lived objects. One instance, created at start-up.</summary>
public sealed class AppServices
{
    public static AppServices Current { get; private set; } = null!;

    /// <summary>Settings, journal and thumbnails. FAUNIX_DATA overrides it (tests against a copy).</summary>
    public static string DataFolder { get; } = ResolveDataFolder();

    private static string ResolveDataFolder()
    {
        if (Environment.GetEnvironmentVariable("FAUNIX_DATA") is { Length: > 0 } custom)
        {
            return custom;
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(local, "Faunix");
        // The app was called Guettor until 13/12/2026: carry its settings, journal and thumbnails over.
        // Runs while the new folder has no settings yet, even if something (an error log) created it.
        var old = Path.Combine(local, "Guettor");
        if (Directory.Exists(old) && !File.Exists(Path.Combine(folder, "settings.json")))
        {
            try
            {
                if (!Directory.Exists(folder))
                {
                    Directory.Move(old, folder);
                }
                else
                {
                    // Settings last, so a half-done move keeps reading the old folder.
                    var entries = Directory.GetFileSystemEntries(old)
                        .OrderBy(e => Path.GetFileName(e) == "settings.json");
                    foreach (var entry in entries)
                    {
                        var target = Path.Combine(folder, Path.GetFileName(entry));
                        if (Path.Exists(target))
                        {
                            continue;
                        }

                        if (Directory.Exists(entry))
                        {
                            Directory.Move(entry, target);
                        }
                        else
                        {
                            File.Move(entry, target);
                        }
                    }

                    if (!Directory.EnumerateFileSystemEntries(old).Any())
                    {
                        Directory.Delete(old);
                    }
                }
            }
            catch (Exception)
            {
                // Could not move it (in use, another instance moving it): read whichever holds the settings.
                if (!File.Exists(Path.Combine(folder, "settings.json")) && File.Exists(Path.Combine(old, "settings.json")))
                {
                    return old;
                }
            }
        }

        return folder;
    }

    private AppServices()
    {
        Store = new SettingsStore(Path.Combine(DataFolder, "settings.json"));
        Settings = Store.Load();
        Journal = new JsonlJournal(Path.Combine(DataFolder, "journal.jsonl"));
        Sorter = new Sorter(new WindowsRecycleBin(), Journal);
        LocateFfmpeg();
    }

    public SettingsStore Store { get; }
    public FaunixSettings Settings { get; private set; }
    public IJournal Journal { get; }
    public Sorter Sorter { get; }
    public Ffmpeg? Ffmpeg { get; private set; }
    public ThumbnailCache? Thumbnails { get; private set; }
    public Exporter? Exporter { get; private set; }

    public VideoLibrary Library => new(Settings.Root, Settings.InboxName, Settings.ExportName);

    public event Action? SettingsChanged;

    public static void Start() => Current = new AppServices();

    public void Update(Func<FaunixSettings, FaunixSettings> change)
    {
        var before = Settings;
        Settings = change(Settings);
        try
        {
            Store.Save(Settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // kept in memory; saved next time
        }

        if (before.FfmpegPath != Settings.FfmpegPath)
        {
            LocateFfmpeg();
        }

        SettingsChanged?.Invoke();
    }

    private void LocateFfmpeg()
    {
        Ffmpeg = Core.Media.Ffmpeg.Locate(Settings.FfmpegPath);
        Thumbnails = Ffmpeg is null ? null : new ThumbnailCache(Path.Combine(DataFolder, "thumbs"), Ffmpeg);
        Exporter = Ffmpeg is null ? null : new Exporter(Ffmpeg, Journal);
    }
}
