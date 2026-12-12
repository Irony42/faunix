using System.IO;
using System.Windows;
using System.Windows.Threading;
using Guettor.App.Infrastructure;

namespace Guettor.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        AppServices.Start();
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Pending trash goes to the recycle bin on the way out.
        AppServices.Current?.Sorter.Commit();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppServices.DataFolder);
            File.AppendAllText(Path.Combine(AppServices.DataFolder, "errors.log"),
                $"{DateTime.Now:O} {e.Exception}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }

        if (MainWindow is MainWindow main)
        {
            main.ShowToast("Une erreur est survenue : " + e.Exception.Message, ToastKind.Error);
            e.Handled = true;
        }
    }
}
