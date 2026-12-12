using System.Globalization;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Guettor.App.Infrastructure;
using Guettor.Core.Media;
using Guettor.Core.Naming;

namespace Guettor.App.Pages;

/// <summary>A video in a list (the sorting queue, the explorer grid).</summary>
public sealed partial class VideoItem : ObservableObject
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public VideoItem(string path)
    {
        Path = path;
        Refresh();
    }

    public string Path { get; private set; }

    public string FileName => System.IO.Path.GetFileName(Path);

    public string FolderName => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) ?? "";

    public string MonthText => Capitalize(Shot.Value.ToString("MMMM yyyy", Fr));

    /// <summary>Sorts the grid's month groups (newest first).</summary>
    public DateTime Month => new(Shot.Value.Year, Shot.Value.Month, 1);

    [ObservableProperty]
    public partial ShotTime Shot { get; private set; }

    [ObservableProperty]
    public partial TimeSpan? Duration { get; private set; }

    [ObservableProperty]
    public partial long Size { get; private set; }

    /// <summary>Still being copied by another program: shown greyed, cannot be sorted.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial ImageSource? Thumbnail { get; private set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool HasDateInName => VideoName.HasDate(FileName);

    public bool IsNight => Shot.Source != ShotTimeSource.FileName && Shot.Value.Hour is >= 20 or < 7;

    public string TimeText => Shot.Source == ShotTimeSource.FileName ? "--:--" : Shot.Value.ToString("HH:mm", Fr);

    public string ShortDateText => Shot.Value.ToString("dd/MM/yyyy", Fr);

    public string DayText => Capitalize(Shot.Value.ToString("ddd d MMM yyyy", Fr).Replace(".", ""));

    public string LongDateText
    {
        get
        {
            return Capitalize(Shot.Value.ToString("dddd d MMMM yyyy", Fr));
        }
    }

    public string DurationText => Duration is { } d ? d.ToString(d.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", Fr) : "";

    public string SizeText => Size >= 1 << 30 ? $"{Size / (double)(1 << 30):0.0} Go".Replace('.', ',') : $"{Size / (1 << 20)} Mo";

    public static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Fr) + s[1..];

    public void MovedTo(string newPath)
    {
        Path = newPath;
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(FolderName));
        OnPropertyChanged(nameof(HasDateInName));
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Shot))]
    public void Refresh()
    {
        var header = AviHeader.Read(Path);
        Shot = ShotTime.From(header, Path);
        Duration = header.Duration;
        try
        {
            Size = new FileInfo(Path).Length;
        }
        catch (IOException)
        {
            Size = 0;
        }

        OnPropertyChanged(nameof(IsNight));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(ShortDateText));
        OnPropertyChanged(nameof(DayText));
        OnPropertyChanged(nameof(LongDateText));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(SizeText));
    }

    public async Task LoadThumbnailAsync()
    {
        if (Thumbnail is null && !IsBusy)
        {
            Thumbnail = await Images.ThumbnailAsync(Path, 240);
        }
    }
}

/// <summary>A category tile: one folder of the root.</summary>
public sealed partial class CategoryTile : ObservableObject
{
    public CategoryTile(string name, string path, string key, int count)
    {
        Name = name;
        Path = path;
        Key = key;
        Count = count;
    }

    public string Name { get; }
    public string Path { get; }

    [ObservableProperty]
    public partial string Key { get; set; }

    [ObservableProperty]
    public partial int Count { get; set; }
}
