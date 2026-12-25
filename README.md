# VideoReDo Reborn 0.3

An independent Windows 11 / WPF video editor inspired by the workflow of VideoReDo TVSuite. It is not affiliated with the original VideoReDo developers.

## Version 0.3 features

- Open video files from the File menu or by drag-and-drop.
- Playback with audio and video through LibVLC / LibVLCSharp.
- Play/pause and stop controls.
- Timeline seeking and live position display.
- Next-frame stepping through LibVLC's `NextFrame()` API.
- Previous-frame stepping by seeking backward approximately one frame duration based on the probed frame rate.
- IN and OUT marking to add unwanted ranges to the Edit Decision List (cut list).
- Sorted cut list with overlapping ranges merged.
- Remove a selected cut or clear the complete cut list.
- Optional cut preview: playback jumps over marked cut ranges. The source file is never modified.
- Media information from FFprobe.
- Volume control.

## Requirements

- Windows 10/11 x64.
- .NET 8 SDK.
- Visual Studio 2022 with **.NET desktop development**, or PowerShell / Windows Terminal.
- Internet access for the first NuGet restore.

LibVLC native binaries are supplied by the `VideoLAN.LibVLC.Windows` NuGet package. FFprobe is still used for detailed media metadata. Put `ffprobe.exe` (and optionally `ffmpeg.exe` for later frame extraction / export work) in `tools\ffmpeg\bin`, or install FFmpeg and add it to PATH.

## Build and run

From the project root:

```powershell
dotnet restore .\VideoReDoReborn.sln
dotnet build .\VideoReDoReborn.sln -c Release
dotnet run --project .\src\VideoReDoReborn\VideoReDoReborn.csproj
```

## Editing a cut

1. Open a video.
2. Play or seek to the beginning of an unwanted section.
3. Click **Mark In**.
4. Seek to the end of the unwanted section.
5. Click **Mark Out + Add Cut**.
6. Repeat for other unwanted sections.
7. Keep **Skip cut segments during playback** enabled to preview the cut decision list.

The 0.3 cut list is an edit-decision list only. It does not yet write a new output file. Smart rendering, frame-index-backed exact navigation, and export are planned for later versions.

## Notes on frame accuracy

LibVLC's playback clock exposes seek positions in milliseconds. Forward stepping uses LibVLC's frame-step command; backward stepping currently seeks backward by one estimated frame duration. This is a practical first playback milestone, not yet the final frame-indexed editing engine required for frame-accurate MPEG transport-stream editing. The next milestone should build a presentation-timestamp frame index from FFprobe and use it for exact IN/OUT positions and deterministic backward stepping.


## Version 0.3.0
- Added MP4/MKV export using FFmpeg; marked cut ranges are removed and remaining video/audio segments are concatenated.
- Added export progress and success/error feedback.
- Improved dark menu styling and toolbar button contrast.
- Export currently re-encodes video to H.264 and audio to AAC for compatibility; it is not smart-rendering or frame-accurate MPEG stream-copy editing yet.
