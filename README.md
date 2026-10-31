# MacAerialScreenSaver

A Windows screen saver, inspired by the macOS Aerial screen savers, that plays video fullscreen.
Built with .NET 8 and WPF.

## Status: Milestone 7 (measured clip quality, glossy Library, codec check)

**New in Milestone 7**
- Every catalogue clip is classified from measurements of the real file, made by the CI job "Measure clip motion" (`tools/motion`): dense optical flow in 6 windows per clip gives the camera's median speed as % of frame width per second; hard cuts, length, resolution, codec and frame rate are recorded too. Measured result: 20 / 20 / 10 (`docs/QUALITY_REPORT.md`). After a visual review against your reference (`catalog.curation.json`) the final verdicts are **17 Approved, 21 Review, 12 Rejected**, listed with reasons in `docs/CATALOGUE_REVIEW.md`. For example the Antarctic iceberg clip was measured "slow" but has a date/time stamp burned in, so it is Rejected. Only the first and end frames of most clips were actually seen; nobody watched the clips end to end. Rejected clips are hidden unless "Show clips not recommended" is ticked (clips you already downloaded stay visible). Review clips carry an "Under review" badge.
- This measures *movement*, not beauty, and it cannot see text or watermarks (those were checked by eye on the contact sheets). Time-lapses (e.g. aurora, Mount Bromo) measure as "slow" because little moves between frames; whether they feel right is your call.
- Glossy glass Library: rounded real thumbnails with a bottom scrim, resolution and length pills, a "On this PC" chip, selection outline, hover zoom, quiet ghost buttons with one accent button per card.
- `MacAerialScreenSaver.exe /codecs` asks the real WebView2 which codecs this PC can decode. On the Windows CI machine (2 CPU cores, no GPU): H.264, VP9, AV1 and VP8 supported (software decoding), HEVC not supported. Your PC may differ (HEVC needs Microsoft's HEVC extension; AV1 hardware decode needs a recent GPU). Clips are never converted; a clip the player cannot decode is skipped and logged.
- Not done: the reference video (`videoplayback.mp4`) was not available to me, so nothing was compared against it. The YouTube playlist (137 videos) still could not be listed, and no YouTube footage is downloaded (licence not verifiable). 4K playback smoothness and memory on a real GPU are not measured by CI.

## Status before Milestone 7: Milestone 6 (curated Library with real thumbnails and preview)

**New in Milestone 6**
- Dark Library with 50 reviewed clips in Cityscapes, Earth from Space, Mountains, Oceans & Coastlines, Islands, Forests & Nature, Underwater and Landscapes. Every card shows a real frame cut by CI from the actual video file (`Library/thumbs`, embedded in the program), the real resolution, duration, size, licence and download state. A card without a picture says "Thumbnail not available".
- Preview player: plays the small stream Wikimedia itself offers (about 360p), so previewing does not download the original. Downloaded videos preview from your PC. If the source has no stream, the button is hidden.
- Tick videos, "Select all shown", "Download selected" with a confirmation (count, total size, skipped items), "Retry failed", per-card Cancel/Resume. Filters by category, search, resolution, length and status; grid or list view; a "Downloaded" tab to preview, add to or remove from the playlist, and delete.
- The player draws no title, date or other text. Clips can carry trims so an end card in the original is never shown. Fill is the default picture size; "Show the whole picture" is optional.
- All metadata comes from `catalog.resolved.json`, written by the CI "snapshot" job from the live Wikimedia API (works even where commons.wikimedia.org is blocked).

**Not covered:** the reference YouTube playlist (137 videos) could not be read automatically (only its header was returned), and YouTube videos are not downloaded because their licence is not verifiable. The catalogue is Wikimedia Commons footage with allowed licences only (public domain, CC0, CC BY, CC BY-SA); Pexels/Pixabay/Mixkit were not added because their licences restrict redistribution and have no verified stable direct URLs. The look is "Aerial-style", not Apple's footage.

## Status before Milestone 6: Milestone 5 (real downloads, verified quality, Windows screen saver registration)

- **Library**: 58 freely licensed clips (Space, Oceans, Nature, Landscapes, Cities), all 1080p or 4K as reported by the
  source API (not by the catalogue). Nothing downloads until you press **Download**; each card shows the real
  resolution, duration, size, author and licence, with progress, cancel, resume and delete. Downloaded clips play offline.
  Low-resolution or portrait files (for example your own) get a note and are shown at their real size, never enlarged
  and relabelled HD.
- **Download errors are specific.** The card says what failed (DNS, refused, timed out, TLS, proxy, HTTP status) and the
  full technical chain is in `%AppData%\MacAerialScreenSaver\app.log`. **Test connection** (Library tab) checks DNS,
  TCP, TLS, the Wikimedia API and the video server step by step and saves `diagnostics.txt`.
- **Crossfade playlist** (WebView2, with a MediaElement fallback). A dissolve between videos, not a seamless loop.
- **Windows screen saver**: the build is one file that can be `MacAerialScreenSaver.scr`. The **Windows screen saver**
  tab (or `Install-ScreenSaver.ps1`) registers it for your user, with no administrator rights.
- **Apple Aerial videos are not used.** See [docs/SOURCES.md](docs/SOURCES.md).

### What has been verified, and what has not

| Item | How it was checked |
| --- | --- |
| Wikimedia requests, real downloads (progress, cancel, **resume from the partial file**, SHA-1 and size check), offline playlist | Run on a **GitHub Windows machine with real internet** on every push ("Live test" step). Two real clips downloaded, cancelled at about 1 to 4 MB, resumed and verified |
| All 58 catalogue titles exist, resolution/licence/size | Same live test asks the real API for each one; the report is in the CI run |
| Single-file `.scr` starts and exits in `/p` mode | CI, on Windows |
| Install script writes the three Windows registry values, the installed copy starts, uninstall removes it | CI, on Windows |
| Real WebView2 plays downloaded WebM clips (decoded 1920x1080) and a 1 s crossfade completes, run from the `.scr` | CI "Self-test" step, on Windows |
| 264 unit tests | CI with xUnit on Windows (also compiled and run on Linux while developing) |
| **Why downloads failed on your PC** | **Not known.** On a normal Windows machine the same code works. Press **Test connection** on your PC; it names the failing step |
| **Windows really starting the screen saver after the idle time** | **Not verified.** CI has no idle desktop. The registry values are verified; the actual start must be confirmed on your PC (see `INSTALL.txt`) |
| Windows' own Screen Saver Settings dialog (Preview button, `/c`) | Not verified. The preview thumbnail stays black (`/p` is not drawn yet) |
| Multi-monitor, 4K smoothness on your graphics hardware, DPI mixes | Not verified. CI machine has one 1024x768 display |

## Install and test on Windows 10 (64-bit)

1. In GitHub open **Actions**, open the newest green run on `main`, download the artifact **MacAerialScreenSaver-win** and
   unzip it into one folder. It contains `MacAerialScreenSaver.scr`, `MacAerialScreenSaver.exe` (same program),
   `Install-ScreenSaver.ps1`, `Uninstall-ScreenSaver.ps1` and `INSTALL.txt`.
2. Follow `INSTALL.txt`. In short: open the `.exe`, download a clip on the Library tab, tick it, **Save and test**
   (a trial run), then on the **Windows screen saver** tab press **Install**, and finally leave the PC idle to see Windows start it.

**Test vs real:** "Save and test" starts `/s /test`, and the log says "manual TEST". A start by Windows (after the idle
time, or Preview in the Windows dialog) logs "Started in screen saver mode (from Windows ...)". Check `app.log` to tell them apart.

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

## Using the screen saver

- Run the exe with no arguments to open settings: pick library videos and/or your own files, transition and
  sound options, then **Save** or **Save and test**.
- `/s` plays the playlist fullscreen on the main monitor (other monitors stay black unless "all monitors" is on). A key press, click, scroll, touch or real mouse
  movement exits (not during the first 0.6 seconds).
- Missing files, unsupported types and playback failures show a message on screen and are written to the log.

### Supported video files

| Extension | Notes |
| --- | --- |
| `.mp4`, `.m4v` | **Best choice.** H.264 video with AAC audio plays on any current Windows |
| `.mov` | Works when the video inside is H.264 |
| `.wmv`, `.avi` | Work when Windows has the matching codec |
| `.mkv` | Works when the video inside is a codec Windows supports (usually H.264) |

`.webm` and `.ogv` play only through the WebView2 player (the library uses them); the MediaElement fallback skips them.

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
- Downloaded videos and their index: `%AppData%\MacAerialScreenSaver\library\`
- Optional extra catalog: `%AppData%\MacAerialScreenSaver\catalog.user.json`
- Log: `%AppData%\MacAerialScreenSaver\app.log` (trimmed automatically when it grows large)
- WebView2 working data: `%AppData%\MacAerialScreenSaver\webview2\`
  (safe to delete)

The trial never changes `settings.json`.

## Automated tests

About 260 xUnit tests cover the library (catalog, licence gate, resumable downloads, offline store, playlist order, player messages) and argument parsing, settings load/save (including damaged files), video file checks,
playback error messages, and the trial's logic: frame timing and loop-gap analysis (with simulated frame data),
scaling text, report text (it never prints a number it did not measure), codec guessing from file headers,
and parsing of the messages the web page sends. They run in CI on every push. They do not test any video
actually playing.

## Roadmap

| Milestone | Goal | Status |
| --- | --- | --- |
| 1 | Skeleton, fullscreen window, exit on input, settings store, CI | Done, tested by hand |
| 2 | Play one local video fullscreen with clear errors | Done, tested by hand. Quality and looping judged poor |
| 3 | Engine trial: MediaElement vs WebView2 | Done. The saver now uses WebView2 (decided on codec support and crossfade needs; no trial numbers were available) |
| 4-8 | Library, downloads, offline cache, crossfade playlist, starter content (Commons) | Done; downloads verified on a Windows CI machine |
| 9 | `.scr` registration, install scripts | Registration verified in CI; **idle-time start awaiting your test**. Draw `/p` preview and per-monitor scenes still open |
| 9 | `.scr` build and installer, `/p` preview, per-monitor scenes, idle watcher | Not started |

## Known limitations

- Crossfade needs WebView2. Without it the fallback plays one video after another with plain cuts.
- Most clips are not designed to loop: the dissolve hides the cut but is not a seamless loop.
- LibVLCSharp is not part of the trial: it adds a roughly 138 MB native package and its WPF video control sits in
  a native window, which makes overlays and crossfades hard. It remains the fallback if WebView2 disappoints.
- The trial reads files from the folder you choose through a local virtual address (`trial.local`) that only the
  trial page can use.
- Mixed-DPI multi-monitor setups need testing on real hardware.
