# Third-party notices

Guettor itself is under the [MIT licence](LICENSE). A published build (`dev\publish.ps1`, folder
`dist\Guettor`) also ships the components below, each under its own licence.

| Component | Version | Licence | Source |
| --- | --- | --- | --- |
| .NET runtime and WPF | 10 | MIT | https://github.com/dotnet/runtime, https://github.com/dotnet/wpf |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | https://github.com/CommunityToolkit/dotnet |
| LibVLCSharp | 3.10.2 | LGPL-2.1 or later | https://github.com/videolan/libvlcsharp |
| LibVLC (VideoLAN.LibVLC.Windows: `libvlc\win-x64`) | 3.0.24 | LGPL-2.1 or later | https://code.videolan.org/videolan/vlc |
| ffmpeg (`ffmpeg\ffmpeg.exe`, when the build includes it) | as copied | LGPL-2.1 or later, or GPL, depending on the build | https://ffmpeg.org |

LGPL text: https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html. The LibVLC and LibVLCSharp
libraries are loose DLLs next to `Guettor.exe` and can be replaced by other builds of the same
version.

ffmpeg is not part of this repository: `dev\publish.ps1` copies the `ffmpeg.exe` it is given, or the
first one on PATH. Whoever shares a build that includes it must follow that build's licence; a GPL
build (for example a "full" build) brings the GPL's source-offer duty, an LGPL build does not.
