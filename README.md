# MacAerialScreenSaver

A Windows screen saver, inspired by the macOS Aerial screen savers, that plays video fullscreen.
Built with .NET 8 and WPF.

## Status: Milestone 3 (playback engine trial)

**The screen saver itself is unchanged since Milestone 2.** It still plays your chosen local video with the
WPF `MediaElement`. Milestone 3 only adds a **test tool** that shows the same video with two engines so we can
choose the right engine with evidence before changing anything.

### What has been verified, and what has not

| Item | Status |
| --- | --- |
| Solution builds, 131 unit tests pass, publish output contains the WebView2 files | Checked by GitHub Actions on every push |
| Preview mode (`/p`) starts and exits cleanly | Checked by a CI smoke test |
| Milestone 1 fullscreen window and exit-on-input | Tested by hand on a Windows PC |
| Milestone 2 video playback | Tested by hand on a Windows PC (picture quality and looping were judged poor) |
| The trial's web page (JavaScript) | Run once in headless Chromium on Linux with a generated clip. It posted the expected messages and had no errors. This is a logic check only, **not** a performance measurement. |
| **The trial window on Windows (WebView2 start-up, both engines, fullscreen, numbers)** | **Not yet tested.** That is what the steps below are for. |

CI cannot judge picture quality, smoothness or looping: a hosted runner has no real monitor or graphics card.

## Run the playback trial

1. In GitHub, open the **Actions** tab, open the latest green run, and download the **MacAerialScreenSaver-win**
   artifact. Unzip it to a normal folder (for example `C:\Trial`).
2. Run `MacAerialScreenSaver.exe`. In the settings window click **Playback trial (compare video engines)...**
   (or run `MacAerialScreenSaver.exe /trial`).
3. The trial opens with the video you already chose in settings, which is the file that looked poor.
   Use **Choose video...** to test another file. The same file must be used for both engines.
4. **Engine 1, MediaElement (current), Fit screen**
   1. Wait for the picture to appear. The report on the right fills in.
   2. Press **F11** for fullscreen and watch for about 20 seconds. Note how sharp it is and whether motion is smooth.
      Press **H** to show or hide the numbers on screen, and **Esc** to leave fullscreen.
   3. Click **Jump near the end** and watch the loop point. Note whether the picture freezes, jumps or goes black.
5. **Engine 2, WebView2, Fit screen:** click the **WebView2** option and repeat steps 4.1 to 4.3 exactly.
   The first start takes a few seconds while WebView2 starts.
6. **Pixel-exact test:** choose **1:1 pixels** and compare both engines again, in fullscreen. Here each video pixel
   is drawn on one screen pixel with no scaling. If 1:1 looks sharp but **Fit screen** looks soft, the cause is
   scaling (video smaller than the screen). If both look soft, the cause is the file itself or the display settings below.
7. Click **Copy report** and paste it into your reply, together with a few words on what you saw for each engine.
   The report keeps the last result of each engine, so one paste covers both.

### What the numbers mean

| Line | Meaning |
| --- | --- |
| `VIDEO` | Size, frame rate, length, file size, average data rate, and a **guess** of the codec from the file header |
| `SHOWN AT` | How big the picture is drawn compared with the video's own size. **UPSCALED** means stretched, which softens it |
| `STARTUP` | Time from setting the source until the engine reported the video open (MediaElement) or drew its first frame (WebView2). The two are **not strictly comparable**; treat them as rough |
| `LOOPING` | WebView2: measured from frame timestamps, the extra time the last frame stayed on screen. MediaElement: **approximate** (about 20 ms accuracy), from how long the playback position took to restart |
| `STUTTER` | WebView2 only: frames skipped or shown late, plus the browser's own dropped-frame count. Variable-frame-rate videos (many phone clips) can show a few false skips |
| `DECODE CHECK` | The browser's estimate for H.264, HEVC, VP9 and AV1 at this video size. "Power-efficient: yes" usually means hardware decoding. It is an estimate, not a guarantee |

### What is NOT measured

- **Sharpness** is judged by eye only. No number is produced.
- **MediaElement stutter** cannot be measured, because MediaElement exposes no frame information. Judge by eye.
- Whether hardware decoding is really in use. Use Task Manager (see below) to confirm.
- **Refresh rate, HDR, colour depth and the graphics card.** Windows settings, listed below.

The plain HTML5 `loop` attribute is tested for WebView2 as the simplest possible loop. A seamless loop or crossfade
between two players is a later milestone and is not part of this trial.

## Why does my picture look poor? Check these

**The decisive test first:** play the same file fullscreen in another player, such as Windows "Movies & TV" or VLC.
If it looks equally poor there, the cause is the file or the display, not this program. If it looks clearly better,
the playback engine is the problem.

**Video properties** (right-click the file, Properties, Details tab, or use the free MediaInfo tool):

| Property | What to look for |
| --- | --- |
| Frame width and height | Lower than your screen (for example 1280x720 on a 1920x1080 or 4K screen) means it is enlarged and will look soft |
| Data rate or total bitrate | Very low for the size (roughly under 8 Mbps at 1080p, under 25 Mbps at 4K) means visible compression blur and blocks |
| Frame rate | 24, 25, 30, 50 or 60 are normal. Odd values or "variable" can cause judder |
| Codec | H.264 plays everywhere. HEVC (H.265), AV1, 10-bit or HDR files are the usual cause of washed-out colour or choppy playback on some PCs |
| Source | Was it downloaded from a video site? Those files are heavily compressed. Screen recordings are often low quality |

**Windows display settings** (Settings, System, Display):

| Setting | What to look for |
| --- | --- |
| Display resolution | Must be the one marked **Recommended**. Anything lower makes everything blurry |
| Scale | 125%, 150% and similar are fine. The trial report shows your value |
| Advanced display, Refresh rate | Should be the monitor's normal rate, for example 60 Hz or more. 30 Hz (often a cable or HDMI limit at 4K) looks choppy |
| HDR, "Use HDR" | If it is on, ordinary video can look washed out. Test with it off |
| Night light and colour filters | Turn off for the test, they change colour |
| Monitor's own menu | Sharpness or "picture mode" settings (such as game or movie mode) can soften or over-sharpen. Try the standard mode |
| Task Manager, Performance, GPU | While a video plays, look at the "Video Decode" graph. Activity there means hardware decoding. Flat at zero with a busy CPU means software decoding |

## Requirements

- Windows 10 or 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build from source
  (the .NET 8 Desktop Runtime is enough to run a published build)
- The **WebView2 Runtime** for the trial's WebView2 side only. It is part of Windows 11 and already on most
  Windows 10 PCs. The saver itself does not need it.

## Build and run

```powershell
dotnet build MacAerialScreenSaver.sln -c Release
dotnet test MacAerialScreenSaver.sln -c Release
dotnet run --project src/MacAerialScreenSaver              # opens settings
dotnet run --project src/MacAerialScreenSaver -- /s        # runs the saver
dotnet run --project src/MacAerialScreenSaver -- /trial    # opens the playback trial
```

## Using the screen saver (unchanged since Milestone 2)

- Run the exe with no arguments to open settings: choose a video, mute or volume, **Save** or **Save and test**.
- `/s` plays the video fullscreen on every monitor, looping. A key press, click, scroll, touch or real mouse
  movement exits (not during the first 0.6 seconds).
- Missing files, unsupported types and playback failures show a message on screen and are written to the log.

### Supported video files

| Extension | Notes |
| --- | --- |
| `.mp4`, `.m4v` | **Best choice.** H.264 video with AAC audio plays on any current Windows |
| `.mov` | Works when the video inside is H.264 |
| `.wmv`, `.avi` | Work when Windows has the matching codec |
| `.mkv` | Works when the video inside is a codec Windows supports (usually H.264) |

Not supported: `.webm` and anything else not listed.

## Command-line arguments

| Argument | Meaning |
| --- | --- |
| `/s` | Run the screen saver fullscreen |
| `/c` | Open the settings window |
| `/p <handle>` | Preview in the Windows settings dialog (not supported yet; exits quietly) |
| `/trial` | Open the playback trial (a test tool, not a Windows screen saver argument) |
| none | Same as `/c` |

## Files the app creates

- Settings: `%AppData%\MacAerialScreenSaver\settings.json`
- Log: `%AppData%\MacAerialScreenSaver\app.log` (trimmed automatically when it grows large)
- WebView2 working data, created only by the trial: `%AppData%\MacAerialScreenSaver\webview2\`
  (safe to delete)

The trial never changes `settings.json`.

## Automated tests

131 xUnit tests cover argument parsing, settings load/save (including damaged files), video file checks,
playback error messages, and the trial's logic: frame timing and loop-gap analysis (with simulated frame data),
scaling text, report text (it never prints a number it did not measure), codec guessing from file headers,
and parsing of the messages the web page sends. They run in CI on every push. They do not test any video
actually playing.

## Roadmap

| Milestone | Goal | Status |
| --- | --- | --- |
| 1 | Skeleton, fullscreen window, exit on input, settings store, CI | Done, tested by hand |
| 2 | Play one local video fullscreen with clear errors | Done, tested by hand. Quality and looping judged poor |
| 3 | Engine trial: MediaElement vs WebView2 | Code and unit tests done. **Awaiting your manual trial** |
| 4 | Move the saver to the chosen engine; system-level exit-on-input; quality settings | Not started, needs your approval after the trial |
| 5 | Continuous playback: playlists, preloading, crossfades | Not started |
| 6 | Video catalog and offline cache (download, checksum, disk space, resume) | Not started |
| 7 | Library screen with thumbnails and downloads | Not started |
| 8 | Starter content, only with verified licences | Not started |
| 9 | `.scr` build and installer, `/p` preview, per-monitor scenes, idle watcher | Not started |

## Known limitations

- The screen saver still loops with a visible restart gap, because it still uses MediaElement. This is what the
  trial is meant to measure and then fix.
- LibVLCSharp is not part of the trial: it adds a roughly 138 MB native package and its WPF video control sits in
  a native window, which makes overlays and crossfades hard. It remains the fallback if WebView2 disappoints.
- The trial reads files from the folder you choose through a local virtual address (`trial.local`) that only the
  trial page can use.
- Mixed-DPI multi-monitor setups need testing on real hardware.
