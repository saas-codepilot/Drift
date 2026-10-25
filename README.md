# MacAerialScreenSaver

A Windows screen saver, inspired by the macOS Aerial screen savers, that plays your own local videos fullscreen.
Built with .NET 8 and WPF.

## Status: Milestone 1 (skeleton only)

**Nothing plays video yet.** What exists today:

- Solution, WPF project, and a small xUnit test project
- Command-line handling the way Windows starts screen savers (`/s`, `/c`, `/p`)
- A borderless black fullscreen window on every monitor that closes the app on any key press,
  mouse click, mouse wheel, touch, or real mouse movement
- Settings file load/save with safe fallbacks, and a log file for errors
- A GitHub Actions workflow that builds and tests on a Windows runner

**Verification status:**
- Verified: the solution restores, builds in Release, and passes its 11 unit tests on a GitHub-hosted
  Windows runner (GitHub Actions run #2).
- Not yet verified: the fullscreen window and exit-on-input behavior on a real desktop.
  Follow "Check that it works" below on a Windows PC to confirm it.

## Requirements

- Windows 10 or 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (to build from source)

## Build and run

```powershell
dotnet build MacAerialScreenSaver.sln -c Release
dotnet test MacAerialScreenSaver.sln -c Release
dotnet run --project src/MacAerialScreenSaver -- /s
```

## Check that it works (milestone 1)

1. `dotnet build` finishes with no errors.
2. `dotnet test` reports all tests passed (11 tests).
3. `dotnet run --project src/MacAerialScreenSaver -- /s` shows a black screen with a line of text on every monitor.
   - Moving the mouse slightly right after launch does nothing (grace period of about 0.6 seconds).
   - After that, a key press, click, scroll, or real mouse movement closes it.
4. `dotnet run --project src/MacAerialScreenSaver` (no arguments) shows an information box with the settings and log file locations.

If any step fails, copy the exact error text into an issue or message.

## Command-line arguments

| Argument | Meaning |
| --- | --- |
| `/s` | Run the screen saver fullscreen |
| `/c` | Open settings (placeholder for now) |
| `/p <handle>` | Preview in the Windows settings dialog (not supported yet; exits quietly) |
| none | Same as `/c` |

## Files the app creates

- Settings: `%AppData%\MacAerialScreenSaver\settings.json`
- Log: `%AppData%\MacAerialScreenSaver\app.log`

## Roadmap

| Milestone | Goal | Done |
| --- | --- | --- |
| 1 | Skeleton, fullscreen window, exit on input, settings store, CI | builds and passes tests in CI; on-screen behavior awaiting manual check |
| 2 | Play one local video fullscreen, with clear errors for missing or unsupported files | no |
| 3 | Looping, playlist, shuffle, smoother loop transitions | no |
| 4 | Settings window: choose videos or a folder, mute/volume | no |
| 5 | Idle watcher (starts the saver after N minutes of inactivity), build a `.scr`, install instructions | no |
| 6 | Multi-monitor and DPI polish, more tests | no |

### Notes on inactivity

When installed as a `.scr` file, Windows itself starts the saver after the idle time chosen in
Screen Saver Settings. The idle watcher in milestone 5 is for running the program as a normal app
without installing it as a system screen saver.

### Known limits and open questions

- Video playback uses WPF `MediaElement`, which relies on the codecs installed in Windows.
  Common H.264 `.mp4` files are the safest choice.
- Mixed-DPI multi-monitor setups need testing on real hardware.
