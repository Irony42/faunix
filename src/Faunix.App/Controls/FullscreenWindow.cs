using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Faunix.App.Infrastructure;

namespace Faunix.App.Controls;

/// <summary>
/// A borderless window over the whole screen that borrows a <see cref="PlayerView"/> from its page and gives it
/// back when it closes. The player keeps playing through the move: its picture is a WPF bitmap, not a native
/// video window.
/// </summary>
public sealed class FullscreenWindow : Window
{
    private readonly PlayerView player;
    private readonly DependencyObject? home;
    private readonly int homeIndex;
    private bool restored;

    public FullscreenWindow(Window owner, PlayerView player)
    {
        this.player = player;
        Owner = owner;
        Title = owner.Title;
        Icon = owner.Icon;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Brushes.Black;
        Foreground = owner.Foreground;
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;
        UseLayoutRounding = true;
        // Open in the middle of the screen that shows the owner, then fill it: a maximised window without a
        // frame covers the taskbar, on the screen it sits on.
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 640;
        Height = 360;
        var screen = Native.MonitorOf(new System.Windows.Interop.WindowInteropHelper(owner).Handle);
        var toDip = PresentationSource.FromVisual(owner)?.CompositionTarget?.TransformFromDevice;
        if (screen is { } s && toDip is { } m)
        {
            var center = m.Transform(new Point(s.X + s.Width / 2.0, s.Y + s.Height / 2.0));
            Left = center.X - Width / 2;
            Top = center.Y - Height / 2;
        }
        else
        {
            Left = owner.Left + 40;
            Top = owner.Top + 40;
        }

        home = player.Parent;
        homeIndex = home is Panel panel ? panel.Children.IndexOf(player) : -1;
        Detach();
        // The window itself cannot fade without being layered: its content fades in from black instead.
        var stage = new Grid { Children = { player }, Opacity = 0 };
        Content = stage;
        player.SetFullscreen(true);

        SourceInitialized += (_, _) => WindowState = WindowState.Maximized;
        Loaded += (_, _) =>
        {
            stage.BeginAnimation(OpacityProperty, Anim.To(1, 220, Anim.Out, 0));
            player.Focus();
            Keyboard.Focus(this);
        };
        PreviewKeyDown += OnKey;
        Closed += (_, _) => Restore();
    }

    /// <summary>Gives the player back to its page (also when the window closes another way).</summary>
    public void Restore()
    {
        if (restored)
        {
            return;
        }

        restored = true;
        player.SetFullscreen(false);
        Detach();
        switch (home)
        {
            case Panel panel:
                panel.Children.Insert(Math.Clamp(homeIndex, 0, panel.Children.Count), player);
                break;
            case Decorator decorator:
                decorator.Child = player;
                break;
            case ContentControl control:
                control.Content = player;
                break;
        }
    }

    private void Detach()
    {
        switch (player.Parent)
        {
            case Panel panel:
                panel.Children.Remove(player);
                break;
            case Decorator decorator:
                decorator.Child = null;
                break;
            case ContentControl control:
                control.Content = null;
                break;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Escape or Key.F or Key.F11)
        {
            // Escape first clears a marked passage, as it does outside full screen.
            if (key != Key.Escape || !player.HandleKey(e))
            {
                Close();
            }

            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Space)
        {
            player.TogglePlay();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && key is Key.E or Key.S)
        {
            e.Handled = true;
            if (e.IsRepeat || Owner is not MainWindow main)
            {
                return;
            }

            if (key == Key.E)
            {
                // The export sheet lives in the main window: leave full screen first.
                Close();
                main.OpenExport(player);
            }
            else if (player.ExportRequest() is { } request)
            {
                // The main window's toast is hidden under full screen: echo the result on the picture.
                _ = ExportDialog.Capture(main, request, echo: player.Flash);
            }

            return;
        }

        e.Handled = player.HandleKey(e);
        if (e.Handled)
        {
            // A key that changed something brings the controls back, as a mouse move does.
            player.WakeControls();
        }
    }
}
