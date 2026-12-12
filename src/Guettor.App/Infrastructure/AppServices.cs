using System.IO;
using Guettor.Core.Library;
using Guettor.Core.Media;
using Guettor.Core.Settings;
using Guettor.Core.Sorting;

namespace Guettor.App.Infrastructure;

/// <summary>The app's long-lived objects. One instance, created at start-up.</summary>
public sealed class AppServices
{
    public static AppServices Current { get; private set; } = null!;

    /// <summary>Settings, journal and thumbnails. GUETTOR_DATA overrides it (tests against a copy).</summary>
    public static string DataFolder { get; } =
        Environment.GetEnvironmentVariable("GUETTOR_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Guettor");

    private AppServices()
    {
        Store = new SettingsStore(Path.Combine(DataFolder, "settings.json"));
        Settings = Store.Load();
        Journal = new JsonlJournal(Path.Combine(DataFolder, "journal.jsonl"));
        Sorter = new Sorter(new WindowsRecycleBin(), Journal);
        LocateFfmpeg();
    }

    public SettingsStore Store { get; }
    public GuettorSettings Settings { get; private set; }
    public IJournal Journal { get; }
    public Sorter Sorter { get; }
    public Ffmpeg? Ffmpeg { get; private set; }
    public ThumbnailCache? Thumbnails { get; private set; }
    public Exporter? Exporter { get; private set; }

    public VideoLibrary Library => new(Settings.Root, Settings.InboxName, Settings.ExportName);

    public event Action? SettingsChanged;

    public static void Start() => Current = new AppServices();

    public void Update(Func<GuettorSettings, GuettorSettings> change)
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
