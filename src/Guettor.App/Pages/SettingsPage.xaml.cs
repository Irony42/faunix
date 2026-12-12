using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Guettor.App.Infrastructure;

namespace Guettor.App.Pages;

public partial class SettingsPage : UserControl, IPage
{
    private readonly MainWindow window;

    public SettingsPage(MainWindow window)
    {
        this.window = window;
        InitializeComponent();
        string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        VersionText.Text = $"Guettor {version}";
    }

    public void OnShown()
    {
        Refresh();
        Focus();
    }

    public void OnHidden()
    {
    }

    public bool HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            window.GoToSort();
            return true;
        }

        return false;
    }

    private void Refresh()
    {
        var s = AppServices.Current.Settings;
        RootText.Text = s.Root;
        RootHelp.Text = Directory.Exists(s.Root)
            ? $"Chaque sous-dossier est une catégorie. Les vidéos à trier arrivent dans « {s.InboxName} », les exports dans « {s.ExportName} »."
            : "Ce dossier n'existe pas : choisissez celui où sont rangées les vidéos.";
        RootHelp.Foreground = (System.Windows.Media.Brush)FindResource(Directory.Exists(s.Root) ? "Muted" : "Danger");
        CardText.Text = s.CardFolder;
        var ffmpeg = AppServices.Current.Ffmpeg;
        FfmpegText.Text = ffmpeg is null ? "Introuvable : pas de vignettes ni d'export." : ffmpeg.Executable;
        FfmpegText.Foreground = (System.Windows.Media.Brush)FindResource(ffmpeg is null ? "Danger" : "Text");
        FfmpegText.FontFamily = (System.Windows.Media.FontFamily)FindResource("MonoFont");
    }

    private string? PickFolder(string title, string initial)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title, InitialDirectory = Directory.Exists(initial) ? initial : "" };
        return dialog.ShowDialog(window) == true ? dialog.FolderName : null;
    }

    private void OnChooseRoot(object sender, RoutedEventArgs e)
    {
        if (PickFolder("Dossier où sont rangées les vidéos", AppServices.Current.Settings.Root) is { } folder)
        {
            AppServices.Current.Update(s => s with { Root = folder, Shortcuts = new(StringComparer.OrdinalIgnoreCase) });
            Refresh();
            window.ShowToast($"Dossier des vidéos : {folder}");
        }
    }

    private void OnChooseCard(object sender, RoutedEventArgs e)
    {
        if (PickFolder("Dossier des vidéos sur la carte", AppServices.Current.Settings.CardFolder) is { } folder)
        {
            AppServices.Current.Update(s => s with { CardFolder = folder });
            Refresh();
        }
    }

    private void OnChooseFfmpeg(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "ffmpeg.exe", Filter = "ffmpeg|ffmpeg.exe" };
        if (dialog.ShowDialog(window) == true)
        {
            AppServices.Current.Update(s => s with { FfmpegPath = dialog.FileName });
            Refresh();
        }
    }

    private void OnOpenData(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppServices.DataFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppServices.DataFolder}\"") { UseShellExecute = true });
    }
}
