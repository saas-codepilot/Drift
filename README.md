# MacAerialScreenSaver

A Windows screen saver, inspired by the macOS Aerial screen savers, that plays your own local video fullscreen.
Built with .NET 8 and WPF.

## Status: Milestone 2 (local video playback)

What works in the code today:

- **Choose a video** in a small settings window (file picker, mute, volume, "Save and test")
- **Fullscreen playback** on every monitor, looping forever
- **Aspect ratio preserved**: the video is scaled to fit and never stretched; leftover space stays black
- **Exit on input**: a key press, click, scroll, touch, or real mouse movement ends the saver (unchanged from Milestone 1)
- **Error handling**: missing file, unsupported file type, unreadable or undecodable video, and videos that take
  too long to open all show a message on screen instead of a silent black screen, and are written to the log
- Windows screen saver arguments `/s`, `/c`, `/p` (see below)

### What has been verified, and what has not

| Item | Status |
| --- | --- |
| Solution builds and unit tests pass on a GitHub-hosted Windows runner | Checked by CI on every push |
| Preview mode (`/p`) starts and exits cleanly | Checked by a CI smoke test |
| Milestone 1 fullscreen window and exit-on-input | Tested by hand on a Windows PC |
| Settings window, file picker, **video playback, looping, aspect ratio, error messages** | **Not yet tested on a real desktop** |

CI cannot test playback. A hosted runner has no real monitor, sound device, or user input,
so the video features need the manual checklist below.

## Requirements

- Windows 10 or 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build from source
  (the .NET 8 Desktop Runtime is enough to run a published build)

## Build and run

```powershell
dotnet build MacAerialScreenSaver.sln -c Release
dotnet test MacAerialScreenSaver.sln -c Release
dotnet run --project src/MacAerialScreenSaver              # opens settings
dotnet run --project src/MacAerialScreenSaver -- /s        # runs the saver
```

## Manual test checklist (Milestone 2)

Use a short MP4 (H.264 video, AAC audio) for the first run.

1. **Settings opens.** Run `MacAerialScreenSaver.exe` with no arguments. A settings window appears.
2. **Video selection.** Click **Choose video...**, pick an MP4. The path appears and the line below turns green ("Ready (... MB)").
3. **Save and test.** Leave "Mute audio" ticked and click **Save and test**.
   - The video should fill every monitor, with black bars if the shape differs (never stretched).
4. **Looping.** Wait for the video to end. It should restart by itself. A very short pause or hitch at the
   restart point is expected in this milestone (see limitations).
5. **Exit on input.** Moving the mouse right at the start does nothing for about 0.6 seconds. After that,
   move the mouse, press a key, click, or scroll: the saver should close. Repeat once per input type.
6. **Settings persist.** Close the settings window, reopen it: your video and mute choice should still be there.
7. **Audio (optional).** Untick mute, move the volume slider, **Save and test**. Sound should play once, not doubled.
8. **Error handling.** Try both of these, each with **Save and test** or `/s`:
   - Save a good video, then rename or delete the file. You should see an on-screen "not found" message.
   - Make a fake video: create a text file and rename it `fake.mp4`, then choose it. Settings accepts it
     (only the name and size are checked), but playback should show an on-screen "could not be played" message.

   In both cases the screen must not stay plain black, and moving the mouse still exits.
9. **Log.** Open `%AppData%\MacAerialScreenSaver\app.log` and check it records the video path, the monitors,
   and `Video opened: ...` with the size and duration.

If anything looks wrong, send the last ~30 lines of `app.log` along with a description.

## Supported video files

| Extension | Notes |
| --- | --- |
| `.mp4`, `.m4v` | **Best choice.** H.264 video with AAC audio plays on any current Windows. |
| `.mov` | Works when the video inside is H.264. |
| `.wmv`, `.avi` | Work when Windows has the matching codec. |
| `.mkv` | Works when the video inside is a codec Windows supports (usually H.264). |

Not supported: `.webm` and anything else not listed. Playback uses the codecs built into Windows.
A file with a supported extension can still fail if it uses a codec Windows lacks (for example some HEVC/H.265
files). In that case the saver shows a message and logs the error code. Re-encoding to H.264 MP4 solves it.

## Command-line arguments

| Argument | Meaning |
| --- | --- |
| `/s` | Run the screen saver fullscreen |
| `/c` | Open the settings window |
| `/p <handle>` | Preview in the Windows settings dialog (not supported yet; exits quietly) |
| none | Same as `/c` |

## Files the app creates

- Settings: `%AppData%\MacAerialScreenSaver\settings.json`
- Log: `%AppData%\MacAerialScreenSaver\app.log` (trimmed automatically when it grows large)

## Automated tests

57 xUnit tests cover argument parsing, settings load/save (including damaged files), video file checks,
file-size text, and playback error messages. They run in CI on every push.

## Roadmap

| Milestone | Goal | Status |
| --- | --- | --- |
| 1 | Skeleton, fullscreen window, exit on input, settings store, CI | Done, tested by hand |
| 2 | Play one local video fullscreen with clear errors | Code and unit tests done; awaiting manual test |
| 3 | Playlist of several videos, shuffle, smoother loop transitions | Not started |
| 4 | Settings for folders and multiple videos | Not started |
| 5 | Idle watcher (starts the saver after N minutes of inactivity), build a `.scr`, install instructions | Not started |
| 6 | Multi-monitor and DPI polish, more tests | Not started |

### Notes on inactivity

When installed as a `.scr` file, Windows itself starts the saver after the idle time chosen in
Screen Saver Settings. The idle watcher in milestone 5 is for running the program as a normal app
without installing it as a system screen saver.

## Known limitations

- **Looping has a small restart gap.** The video restarts when it ends, which can cause a brief pause or flicker.
  A seamless loop is planned for Milestone 3.
- **One video, same on every monitor.** Each monitor decodes the video separately, so a 4K video on several
  monitors needs a capable PC. Only the first monitor's window plays sound.
- **Only one video** can be chosen at the moment.
- **No Windows preview thumbnail** (`/p`) yet.
- **Not yet installable as a real `.scr`.** Until Milestone 5, start it with `/s` or "Save and test".
- Mixed-DPI multi-monitor setups need testing on real hardware.
