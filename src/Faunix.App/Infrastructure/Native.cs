using System.IO;
using System.Runtime.InteropServices;
using Faunix.Core.Sorting;

namespace Faunix.App.Infrastructure;

internal static partial class Native
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    /// <summary>Dark frame, rounded corners and a border in the theme's colour (Windows 11; ignored before).</summary>
    public static void StyleWindow(nint hwnd, uint borderBgr, uint captionBgr)
    {
        int dark = 1, round = 2, border = (int)borderBgr, caption = (int)captionBgr;
        DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
        DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int));
        DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public int MonitorLeft, MonitorTop, MonitorRight, MonitorBottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
    }

    private const uint MonitorDefaultToNearest = 2;

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    /// <summary>The bounds, in device pixels, of the screen that holds most of the window.</summary>
    public static System.Windows.Int32Rect? MonitorOf(nint hwnd)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        nint monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == 0 || !GetMonitorInfo(monitor, ref info))
        {
            return null;
        }

        return new System.Windows.Int32Rect(info.MonitorLeft, info.MonitorTop,
            info.MonitorRight - info.MonitorLeft, info.MonitorBottom - info.MonitorTop);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public nint Hwnd;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public nint NameMappings;
        public string? ProgressTitle;
    }

    private const uint FoDelete = 3;
    private const ushort FofSilent = 0x0004, FofNoConfirmation = 0x0010, FofAllowUndo = 0x0040, FofNoErrorUi = 0x0400;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct op);

    /// <summary>Sends one file to the recycle bin, silently.</summary>
    public static void SendToRecycleBin(string path)
    {
        var op = new ShFileOpStruct
        {
            Func = FoDelete,
            From = path + '\0' + '\0',
            Flags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi,
        };
        int result = SHFileOperation(ref op);
        if (result != 0 || op.AnyOperationsAborted != 0)
        {
            throw new IOException($"La corbeille a refusé le fichier (code {result}).");
        }
    }
}

/// <summary>
/// The Windows recycle bin. Refuses drives without one (removable media), where the shell would delete
/// for good without asking.
/// </summary>
public sealed class WindowsRecycleBin : IRecycleBin
{
    public void Recycle(string path)
    {
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
        if (drive.DriveType != DriveType.Fixed)
        {
            throw new InvalidOperationException($"Pas de corbeille sur le lecteur {drive.Name} : la vidéo reste en place.");
        }

        Native.SendToRecycleBin(path);
    }
}
