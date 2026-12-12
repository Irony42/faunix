# Guettor — agent guide

Guettor is a Windows desktop app that sorts trail-camera videos. It imports the SD card into
`<root>\A trier`, names each file after the time it was filmed, plays the videos one by one and moves
each to `<root>\<Animal>` (or to the recycle bin) with one key. It also browses the folders, repairs
badly dated names and exports a video or a clip to MP4.

The interface and user-facing messages are in French. Code, comments, commits and agent docs are in
English; the README is in French. The original plan with mock-ups is `docs/plan.html`.

## Commands

| Command | What it does |
| --- | --- |
| `dotnet build Guettor.slnx` | Builds everything (warnings are errors) |
| `dotnet test Guettor.slnx` | All unit tests (xUnit). Must be green before any commit |
| `$env:GUETTOR_LIBRARY='D:\Camera chasse'; dotnet test Guettor.slnx --filter RealLibraryTests` | Read-only check of the filming-time reader and the name repair on the real library |
| `.\dev\publish.ps1 -Ffmpeg <path>` | Self-contained build in `dist\Guettor`, ffmpeg copied into `dist\Guettor\ffmpeg` |
| `.\dev\install.ps1` (`-Uninstall`) | Mirrors `dist\Guettor` into `%LOCALAPPDATA%\Programs\Guettor` and adds the Start menu shortcut. Run it from the user's terminal: an agent's sandboxed shell may write `%LOCALAPPDATA%` to a private copy |
| `$env:GUETTOR_DATA='D:\Guettor-test\data'` then run the app | Settings, journal and thumbnails in that folder instead of `%LOCALAPPDATA%\Guettor`: test on a copy of the library, never on the real one |

## Layout

```
src/Guettor.Core/           No UI, net10.0, fully tested.
  Media/AviHeader.cs        Filming time (Jeilin strd block), duration and size from the AVI header
  Media/ImageAdjust.cs      Brightness/contrast/gamma: VLC values and the same maths as an ffmpeg lutyuv
  Media/Ffmpeg.cs           Command lines (export, frame) and the process runner with -progress parsing
  Media/ThumbnailCache.cs   One JPEG per video, keyed by path + size + mtime
  Naming/                   ShotTime (where the filming time comes from), VideoName (AAAA-MM-JJ_name,
                            "(2)" suffixes, original key), NameRepair (undated and UTC-shifted names)
  Import/                   LibraryIndex (camera name + size), ImportPlanner, Importer (.part then rename),
                            CardCleaner (erases card videos whose library copy has every byte equal)
  Library/                  VideoLibrary (root, inbox, export, categories = sub-folders), FileState
  Sorting/                  Sorter (move, deferred trash, undo), Journal (JSON lines)
  Settings/                 GuettorSettings + SettingsStore (JSON), ShortcutAssigner (stable keys)
tests/Guettor.Core.Tests/   xUnit; Fixtures/*.bin are real AVI headers (bytes before the frames only)
src/Guettor.App/            WPF window (net10.0-windows), no logic worth testing apart from wiring.
  Infrastructure/           AppServices (one instance: settings, sorter, ffmpeg), Anim (easings, helpers)
  Video/VlcPlayer.cs        LibVLC through video callbacks into a WriteableBitmap (adjust filter works there)
  Controls/                 PlayerView (transport, picture settings, I/O marks), ExportDialog (sheet + capture)
  Pages/                    ImportPage, SortPage, ExplorerPage, SettingsPage; IPage gets the keys first
```

## App traps

- Keys: digits on an AZERTY keyboard arrive with Shift; accept digits with or without it.
- The window routes keys to the page only when no TextBox has the focus, and to nothing else while
  the export sheet is open. A page that rebuilds a list must not let the transient selection open
  or close the preview (see `suspendSelection` in ExplorerPage).
- `ListCollectionView.DeferRefresh` plus collection changes throws: ExplorerPage builds a new view
  instead.
- VLC keeps the file open for a moment after `Close()`: moves and renames retry for a few seconds.
- PowerShell 5.1 scripts that contain French text need a UTF-8 BOM (or build accented letters with
  `[char]0xE9`, as `dev\install.ps1` does). In a double-quoted string, `"$name:"` is a parse error:
  write `"${name}:"`.

## Rules that are easy to break

- **The filming time comes from the AVI header, never from the file dates.** The camera's chip writes
  `"Jeilin  CDVR"` then six bytes (year - 2000, month, day, hour, minute, second) in the video stream's
  `strd` chunk. Creation time becomes the copy date on the PC; last-write time is an hour off across
  daylight-saving changes. Only a file without the block (re-encoded elsewhere) falls back to
  last-write time, flagged as unreliable.
- **Never convert to UTC.** The camera clock has no time zone. The old tool's `toISOString()` gave 71
  videos filmed between midnight and 2 a.m. the previous day; `NameRepair` finds and fixes exactly them.
- **Never overwrite, never delete for good.** Every move and copy goes through `VideoName.FreePath`
  (`name (2).ext`); trash means the Windows recycle bin, deferred until out of the undo window.
- **Two files are the same video when the camera name and the size match.** The camera restarts at
  DSCF0001 each time the card is emptied and its clock has been reset before.
- The categories are the root's sub-folders, minus the inbox, the export folder and hidden/dot folders.
  The app writes nothing in the root besides the videos: settings, journal and thumbnails live in
  `%LOCALAPPDATA%\Guettor`.
