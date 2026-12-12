using System.Windows.Controls;
using System.Windows.Input;

namespace Guettor.App.Pages;

/// <summary>Browses every folder of the library (thumbnail grid, filters, moves).</summary>
public partial class ExplorerPage : UserControl, IPage
{
    private readonly MainWindow window;

    public ExplorerPage(MainWindow window)
    {
        this.window = window;
        InitializeComponent();
    }

    public void OnShown() => Focus();

    public void OnHidden()
    {
    }

    public bool HandleKey(KeyEventArgs e) => window is null;
}
