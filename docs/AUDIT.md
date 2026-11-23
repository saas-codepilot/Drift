# Audit at commit e191937 and comparison with OrangeJedi/Aerial

## What already worked (kept, not rewritten)
- Catalogue: 50 clips with Wikimedia Commons sources, licence gate (public domain, CC0, CC BY, CC BY-SA only), embedded resolved snapshot (works when `commons.wikimedia.org` is unreachable), real thumbnails cut by CI.
- Downloads: one at a time, `.part` files with resume, size and SHA-1 verification, free-disk-space check before starting, cancel, retry, specific network error text, DNS-over-HTTPS fallback.
- Persistence: `%AppData%\MacAerialScreenSaver\library\index.json` + `metadata.json`. Downloaded videos are listed from this index on start, so they stay available offline. A JSON index is enough for ~50 entries; a database would add a dependency and no capability.
- Playback: WebView2 crossfade player with preloaded next clip, Fill/Fit, shuffle, per-monitor playlists, mute/volume. Local MP4/MOV/WebM/MKV import.
- Windows integration: single-file `.scr`, per-user registration, `/s /c /p` handling, exit on input.

## Concrete gaps found
| # | Gap | Fixed in this change |
|---|-----|---|
| 1 | Product still named MacAerialScreenSaver, no icon (default exe icon, no tray) | Renamed AeroScape (exe, window, product info), generated icon, embedded in exe and window |
| 2 | Starting the app twice opened two windows | Single instance: second launch asks the first to show itself |
| 3 | No tray icon or menu | Tray: Open Gallery, Start Screensaver, Pause/Resume, Exit; close-to-tray keeps downloads running |
| 4 | No installer, Start Menu or desktop shortcut | Inno Setup per-user installer (Start Menu, optional desktop shortcut, optional start with Windows, optional set as screen saver); user data is never removed |
| 5 | No favourites | Star on cards, saved immediately, "Favourites" filter |
| 6 | Storage only shown as one line | Storage panel: downloaded size, free space, unfinished downloads, clear unfinished, delete all |
| 7 | No start-with-Windows option | HKCU Run entry (`/tray`), applied immediately |
| 8 | Saver kept running behind lock / sleep | Saver closes on session lock, sign-out, remote connect and suspend |
| 9 | No way to pause the saver | Pause/Resume (tray and Settings); Windows-started runs exit at once while paused, manual test still works |
| 10 | Tabs named after implementation | Discover, Downloads, My Library, Settings, Windows screen saver; categories remain the sidebar |

## Still open (honest list)
- Next / previous controls while the saver runs are **not** implemented: any key must exit the saver, so there is no safe key for them. Shuffle exists.
- Windows' own preview box in the Screen Saver dialog (`/p`) now shows the AeroScape icon on a dark background (not the video); written in this milestone and **not yet seen on a real PC**.
- No Apple Aerial catalogue: Apple's videos are not licensed for redistribution, and this project only uses clips whose licence has been verified.
- Thumbnails are stored as small JPGs inside the program; videos are only decoded when previewed or played.
- The installer needs the .NET 8 Desktop Runtime to be installed (the program is framework-dependent to keep the download small).
- 4K60 smoothness, multi-monitor behaviour, idle start and the tray on a real desktop have not been verified by the maker; only CI (build, tests, installer install/uninstall) ran.

## Comparison with OrangeJedi/Aerial
| | OrangeJedi/Aerial | This project |
|---|---|---|
| Stack | Node.js + Electron (a bundled Chromium plus Node, JavaScript) | .NET 8 WPF + WebView2 (uses the Edge runtime already on Windows) |
| Content | Apple's Aerial videos (listed in `videos.json`) | Clips with verified free licences, source and licence stored per video |
| Download | Optional, for offline play | On demand, resumable, checksum-verified, offline index |
| Overlays | Clock, date, weather-style overlays | None (not requested) |

Decision: do **not** migrate. Electron would add roughly a browser's worth of download size and memory for no capability this project lacks, and the core value (verified licences, resumable verified downloads) already exists here. Ideas worth borrowing later: optional clock overlay, and a JSON-editable catalogue (this project already reads `catalog.user.json`).


## Milestone: why Discover showed only five videos (investigated at b5fbd78)
What was checked, from the code and data (nothing here could be rendered; the window was not seen):
- The embedded catalogue holds 50 entries (51 after this change). `CatalogLoader` does not drop or cap entries.
- `LibraryService` builds one card per catalogue entry. No `Take`, page size or "downloaded only" filter exists.
- `LibraryFilter` hides only clips whose measured/curated verdict is Rejected (12 of 50) unless they are downloaded or "Show clips not recommended" is ticked, so the default Discover list is 38 clips (a unit test asserts at least 30).
- So the data and the filter cannot produce five cards. The five you saw match the number of clips you had downloaded.
- The remaining suspect is layout: the installed build (e3d6050) laid the cards out with a panel that sized thumbnails in a second pass, and the grid sat in a scroll viewer with a large bottom margin. b5fbd78 made the panel compute card width in one pass, added a visible "N of M shown" line and a log line (`Discover: N catalogue entries, N shown by default...` in `app.log`). **If the new build still shows five cards, send that log line**: it tells us whether the list is short or only the drawing is.

## Milestone: personal library, display changes
- My Library rows are now `LocalVideoItem` (path only; file never copied or uploaded): size, "Your file" label, favourite star, per-row Remove, "Remove missing files", empty state. Files are re-checked every time the window is activated, so a moved or deleted file is flagged immediately.
- The saver skips missing or unsupported personal files and logs why (unchanged, now covered by a test).
- The saver closes when the display layout changes (monitor plugged, unplugged, resolution change) after the first 4 seconds, because windows would otherwise sit on the wrong monitors. Not verified on a real multi-monitor PC.

## Catalogue additions this milestone
Reviewed contact sheets (real frames) of the 56 candidates that were not in the catalogue. Only **ISS 4K Crew Earth Observations** (NASA, public domain, 3840x2160, 67 s) was clean enough. Rejected for what is visible in the frames: Crew Earth Observations (4K) (faint watermark), Europe from Space in 4K (city labels and overlay), Aurora Australis (timestamp), Alexander Gerst timelapses (ESA logo burned in, very dark), Jeff's Earth (black frames), Belarus forest (heavy motion blur), Lala Lake (logo). **Deserts stay empty**: no desert aerial that is both freely licensed and clean was found on Commons. Pexels, Pixabay and Mixkit were not added: their licences forbid redistributing the files and this project has no verified direct-download path for them.


## Milestone: remaining core features - classification at 684ac31
| Item in the brief | State at 684ac31 | Done in this milestone |
|---|---|---|
| Detail/preview view with title, category, duration, resolution, size, licence/source | Already working (window with loading, error and "no preview stream" text, play/pause/scrub, Download, Skip, Source page, Close) | Reused. Added **Retry** after a failure and **full screen** (the player's own full-screen button now makes the window cover the screen) |
| Preview of a personal file | Missing | **Preview** button on each My Library row (same window, file played from where it is) |
| "Location" in the detail view | Not available: Commons gives no reliable location field, so none is shown rather than guessed | - |
| Crossfade, fill/fit, shuffle/sequential, no repeats until the list has played through | Already working (`PlaylistController` plays a full shuffled pass before any repeat and never starts a pass with the clip just played) | Reused |
| Missing/deleted/corrupt videos in the saver | Already handled (skipped, logged) | Test added in the previous milestone |
| Idle start, input exit, lock/sleep/display-change safeguards | Already working | Reused |
| Windows preview box (`/p`) black | Not implemented | Small child window with the icon (see above). Falls back to exiting quietly if it cannot draw |
| **Sleep the PC after the screen saver** | Not implemented | **New** (below) |
| Search, sort, category, favourites | Already working | Nothing genuinely missing, so unchanged |
| Playlist (all/none, order, shuffle, persistence) | Already working | Reused |
| Local MP4/MOV import, missing-file flag, remove (never deletes the original) | Done in the previous milestone | Preview added |
| Storage totals, free space, cancel, retry, incomplete cleanup | Already working | Reused |
| Installer, tray, single instance, icon, start with Windows, upgrade keeps data | Already working, checked by CI (install/uninstall) | Reused |
| 25-30 more verified clips | Not met | See "Catalogue" below |

### Sleep after the screen saver
- Settings, on the **Windows screen saver** tab: a checkbox and a minutes list (1, 5, 10, 15, 20, 30, 45, 60, 90, 120; default 30; 1 is for testing). Saved with Save. Default: off.
- The count starts when the saver windows are on screen (from Windows after the idle time, or from Start Screensaver / Save and test), never when the gallery opens. It belongs to that one saver process: any exit (key, mouse, lock, sleep, display change) stops it, and a later run builds a new timer, so an old timer cannot fire later.
- When the time is up the saver closes first, then the program asks Windows to sleep through `Application.SetSuspendState(Suspend, force: false, disableWakeEvent: false)` (the managed wrapper of the documented `SetSuspendState` Win32 API). Not forced, not hibernate. Windows' power policy still applies; a refusal or error is written to `app.log` and the PC simply stays awake.
- Tests (`SleepTimerTests`): a fake clock moves time, so CI never sleeps a machine. They cover not starting early, firing exactly once, cancel, restart, a stale timer never affecting a new run, the 1-minute test value, clamping, defaults, old settings files and a settings round trip.
- **Not verified on a real PC** (CI has no sleep state): the real call to Windows and what a given PC does with it.

### Real-PC check of sleep (about 3 minutes)
1. Settings, Windows screen saver tab: tick "Put the PC to sleep...", choose **1** minute, click **Save** (the tray's Start Screensaver reads the saved file).
2. Close nothing else that blocks sleep (a video call, a download manager). Tray icon, **Start Screensaver**. Leave mouse and keyboard alone.
3. After about 1 minute the saver should close and the PC should go to sleep. Wake it. Then open `%AppData%\MacAerialScreenSaver\app.log` and look for `Sleep after the screen saver is on`, `closing it and putting the PC to sleep` and `Sleep requested from Windows.`
4. Cancel check: start the saver again and press a key after 20 seconds. The PC must stay awake past the minute, and the log must not show a sleep request for that run.
5. If it does not sleep, the log line `Sleep after the screen saver did not work: ...` gives the reason. Afterwards set the minutes back to 30 or untick the box.

### Catalogue
Nothing was added in this milestone: no further candidate that passed the same visual checks was found, and the Desert category is still empty. The shortfall is reported, not padded.

## Milestone: verified catalogue expansion (base 67bdf43)
- Added 17 clips (all 4K, all `upload.wikimedia.org`): Oceans & Coastlines +9, Forests & Nature +3, Mountains +2, Islands +1, Landscapes +1, Cityscapes +1. Catalogue is now 68 entries (was 51). Only `catalog.json`, `catalog.curation.json` and generated data changed; no code changes, so favourites, playlists and downloads are untouched.
- New clips: 14 Approved, 3 Review (Warilla, Bottlenose Dolphins, The Burren).
- Verified by CI: every URL resolves through the Commons API (snapshot), thumbnails and previews generated, motion/cuts/codec measured, guard and live-download tests.
- Not verified: playback on a real Windows PC (including the AV1 clips), real downloads in the installed app, visual review beyond five frames per clip.
- Shortfall against the 25-30 target and rejection reasons: `docs/CATALOGUE_REVIEW.md`.

## Milestone: Widget Engine + Clock and Date Studio (base ec44aaa)
**Implemented (code in `src/MacAerialScreenSaver/Widgets/`)**
- Widget model with versioned, migrating JSON store (`WidgetStore`): damaged files fall back to defaults and are kept as a bad copy; older files are migrated and a backup is written.
- Clock and Date widgets with 7 clock styles (digital, minimal, large typography, analog, flip, luxury, compact), font family/size/weight/italic, colour, opacity, letter spacing, alignment, shadow, 12/24 h, seconds, weekday, date format, transparent/solid/glass background, border, corner radius.
- Positioning as screen fractions (one layout fits any resolution), 7 anchor presets plus custom, snapping to edges, centre and other widgets, resize handles, z-order, add/remove/duplicate/reset, undo/redo.
- Layout profiles (new/duplicate/delete) and per-monitor layout assignment with fallback to the default layout. Monitors are keyed by Windows device name with fallbacks (`MonitorKeys`, `MonitorHelper.GetMonitors`).
- Widget Studio tab in the normal settings window with live preview; Clean Mode hides all widgets and restores the saved layout when turned off. New installs start in Clean Mode.
- Overlay: each monitor gets its own click-through, no-activate, topmost `WidgetOverlayWindow` above the video windows (`App.xaml.cs`). Widgets use their own 1 s timer and do not touch the video player, so changing a widget cannot restart playback (architecture tests check the widget code has no video types).

**Not implemented in this milestone:** weather, world clock, calendar, sunrise/sunset, music, system monitor, countdown, quotes, widget theme presets, spanning/independent video per monitor, and the other roadmap sections B, D, E, F, G.

**Verification**
- Automated (CI, `Build and test`): unit tests for formatting, layout math, snapping, resize, settings and Clean Mode, layout operations, undo/redo, store save/load/migration/corruption, widget rendering on the CI desktop, and architecture checks. Latest full run before this entry: 383 passed, 0 failed.
- CI build: the Windows build is uploaded as the `AeroScape-win` artifact.
- Added after: a test that creates a real overlay window on the CI desktop and checks its Windows styles and size (topmost, click-through, no-activate, covers only the widgets). It checks properties, not appearance.
- **Not verified on a real PC:** how the widgets look over playing video, drag and drop with a mouse, behaviour on several monitors with different DPI, z-order against the video windows after wake or display change. These need the manual steps in the final report.

## Widget Studio update: gallery, more styles, more widgets
- Fixed on a real PC report: the editor preview was empty (stage size never set). Now sized on load, on visibility and on resize; test added.
- The gallery shows only the widget on a small chip (no whole screen). Clicking a chip, or **Customize**, adds it and selects it in the large preview below; **Use default** adds it unchanged.
- 18 clock styles (digital, minimal, large typography, analog x4, flip, tiles, luxury, compact, neon, terminal, typewriter, handwritten, stacked, words, binary) and 8 more widget types.
- Data sources (no invented data): world clock uses Windows time zones; countdown uses the date you set; quotes are a small built-in set plus your own lines; sunrise/sunset is calculated from the latitude and longitude you enter; system monitor reads CPU, memory, battery and network from Windows (no temperature, no reliable sensor access); weather calls the free Open-Meteo service (needs internet and a location, shows loading/error states); calendar shows the month grid and says no account is connected for events.
- **Not implemented:** Music (needs Windows media-session access, not built), calendar account events, widget theme presets.
- Not verified on a real PC: the look of each style and widget, weather over a live connection, system readings on real hardware. CI covers formatting, calculations, parsing, layouts and compile/build only.

## Milestone: Advanced Widget Ecosystem + Premium Glass (base f66aba6)
**Design language.** Six editable themes (Premium Glass, Minimal, Classic, Modern Dark, Luxury, Neon). A theme sets background, glass intensity, border, corner radius, glow, accent and shadow; every value stays editable per widget. Glass is a layered surface (tint, top highlight, thin border, soft ambient glow). Windows cannot blur the video behind a window in a way that is safe over moving video, so there is no real blur; text readability is kept by the tint and shadow. The Widget Studio gallery, the editor preview and the screen saver overlay all use the same `WidgetVisual` renderer.

**Widgets and variants** (each variant is a different arrangement; a test checks that no two variants of a widget render the same)
- Weather (standard, compact, expanded, glass tiles), Music (card, compact, minimal), Calendar (month, week strip, agenda, next event), World clock (list, cards, 24-hour timeline), System monitor (detailed, compact, graph), Sunrise and sunset (standard, sun arc, minimal), Countdown (standard, big days, anniversary), Quote (standard, typographic), Stopwatch (digital, minimal), Focus timer (ring, digital), plus the 18 clock styles and two date styles.
- Parts can be switched off per widget (artwork, progress, humidity, UTC offset, and so on).

**Real data sources**
- Music: the Windows media session (`GlobalSystemMediaTransportControlsSessionManager`), read in the background at most every 2 s. No session means "Nothing playing"; nothing is invented.
- Calendar: events come only from an .ics file on this PC or an https/webcal iCalendar link you provide (Google, Outlook and Apple calendars offer such a link). The parser handles title, times, all-day, location, cancelled events, excluded dates and daily/weekly/monthly/yearly repeats. No account sign-in and no Windows calendar permission is used; with no source the widget says no calendar is connected. Last good events are kept when a refresh fails.
- Weather: Open-Meteo (current, feels-like, humidity, wind, 24 hourly, 7 daily, sunrise and sunset), refresh interval 5 min to 3 h, last good answer kept on disk and shown as old when offline.
- World clock: Windows time zones; custom cities as "Name | Time zone id"; day or night from the sun's height when the city has coordinates.
- System monitor: CPU, memory, battery and charging, network up/down speed, uptime from Windows counters.
- Sun: calculated from the coordinates you enter (sunrise, sunset, golden hour, daylight length and remaining).
- Stopwatch and focus timer: state is saved in the widget, so a timer started in the Studio keeps counting on the screen saver.

**Studio.** Category navigation, search, favourites, recently used, variant and theme choice, Add / Customize / Duplicate / Remove, per-widget settings that show only what the selected widget supports. Profiles: new, rename, duplicate, delete, default, per-monitor assignment, import and export as `.aeroscape-layout.json` (import adds a new profile and never overwrites). Settings file version 2; version 1 files load unchanged (an old non-compact world clock keeps its look as the "cards" layout).

**Not implemented / limits.** Calendar events from a Windows or Microsoft account (only .ics file or link). No real background blur. No system temperature. Music has no playback controls (display only; the overlay is click-through by design). Spanning or independent video per monitor and the other roadmap sections remain unbuilt.

**Verification.** CI (`Build and test`) compiles the app and runs the unit tests: parsers, calendar service states, media progress and throttling, timers, anniversaries, variants, hidden parts, themes, profile import/export, migration, rendering of every variant with every theme. **Not verified on a real PC:** how the glass looks over moving video, real media sessions from Spotify/browsers, real calendar links, battery and network readings, multiple monitors and DPI, wake and display-change recovery of the overlay.

## Milestone: Premium Cinematic Playback Engine (base fb3278e)
**Audit result.** Already there and reused: the WebView2 two-video crossfade page (`PlayerHtml.cs`), the MediaElement fallback, `PlaylistController`, `PlaylistBuilder`, per-monitor `ScreenSaverWindow`, exit-on-input, single-instance, sleep timer. Improved or new are listed below. Widgets are not touched: they run in their own overlay windows with their own timers, and the playback settings file has no widget data.

**Transitions** (style plus length 0-8 s, with a preview in Settings): smooth crossfade, slow cinematic dissolve, crossfade with a dark veil, fade through black, dip to black, instant cut. The next clip is loaded before it is needed; an overlapping style never shows less than one full picture (no black flash), a through-black style never shows two pictures. A clip that fails to load is skipped without a transition into nothing.

**Playback logic.** Order: smart shuffle (default), random shuffle, sequential. Smart shuffle plays every video once per pass, puts the videos played most recently (kept between sessions in `playback-history.json`) last, and never repeats the clip that just played. Minimum and maximum time per clip, playback speed 0.5-1.5x. Missing files are passed over; a clip that fails twice is left out for the session; when nothing playable is left the screen says so instead of staying black.

**Picture.** Fill, smart crop (shows the whole picture when filling would cut away more than a quarter), fit, original size; crop position; brightness, contrast, colour strength and a light warmth (CSS filters, only applied when changed). Footage is never stretched.

**Quality.** Resolution tier (SD, 720p, 1080p, 1440p, 4K), frame rate, codec, and a compatibility note per video. "Played on this PC" appears only after a video has really played here (size and measured frame rate come from the page). Nothing promises smooth 4K.

**Audio.** Off by default, one volume, mute, fade out and in around a transition, per-video "keep silent", sound only on the main monitor, never two clips at once (checked in the Chromium harness).

**Recovery.** If the web player stops, it is restarted up to 3 times in 10 minutes with growing pauses (0.5, 2, 5 s), then the basic player takes over. After two runs in a row that ended without closing normally, the next run starts in the basic player. All of it can be switched off (Recover automatically). Decisions are logged.

**Settings.** The Playback tab is now grouped: Playback behaviour, Transitions, Video display, Quality and compatibility, Audio, Shuffle and playlist, Recovery. Old settings files load with the new defaults (the old Shuffle and Fill choices are kept as the new order and picture mode).

**Verification.** CI unit tests (transition timeline, sequencing, history, recovery, display maths, quality, audio, migration, page config), the existing page tests (updated: the page now has one empty veil element besides the two videos), a new Chromium harness (`tools/player-harness`, 26 checks over generated clips: transitions, dark samples, broken clips, limits, speed, picture, filter, audio levels, frame rate). Chromium is the same engine family as WebView2 but it is not WebView2 and not a Windows PC. **Not verified:** real playback of the catalogue clips on Windows (AV1/HEVC decoders, 4K on real graphics hardware), the look of the transitions on your screen, multiple monitors, sleep and wake and display changes with the new restart logic.

## Milestone: Widget Studio Gallery Redesign (base 31df38a)

**Cause of the uneven gallery.** Every variant was its own card in a `WrapPanel`, and each card's height followed its widget's shape (a clamped preview chip plus a free-height description), so rows were ragged and 50+ cards were shown at once.

**New model.** One card per widget type (`WidgetGallery.Types`, built from `WidgetPreset.All`, so nothing is defined twice). A click opens a centered popup (`WidgetStylePicker`) with a live preview of every style of that type, a larger preview of the chosen one, favourite stars, Add Widget, Customize and Close. Cards and popup tiles are laid out by `ResponsiveGrid` (equal width and height, columns follow the width, no coordinates). Adding still goes through `WidgetPreset.Create()` and `LayoutOps.AddConfigured`, so the widget, undo, themes and layouts are unchanged.

**Search, favourites, recent.** Search matches type name, description and category, and the name and description of each style (searching "Flip" shows the Clock card and opens the popup with Flip chosen). Favourites and Recent still store the same `Kind/Style/Variant` keys, so saved favourites, recent entries, layouts and profiles load as before. The category "World" is now labelled "World Clock" (display only; it was never stored).

**Verification.** New unit tests (`WidgetGalleryTests.cs`): one card per kind, every preset in its own popup once, every variant reachable, every style creates the right real widget, search/favourites/recent, equal card sizes without overlap at several widths, popup shows every style. **Not verified:** how the gallery and popup look on a real screen, at other DPI scales, and in the Light theme.

## Milestone: Professional Multi-Monitor Support (base 997239e)

**Reused.** `MonitorHelper` (EnumDisplayMonitors), `MonitorInfo` keys (`DISPLAYn`), `ScreenSaverWindow`, `PlaylistController`, per-monitor widget layouts (`WidgetSettings.LayoutFor`) and `WidgetOverlays`. Single-monitor behaviour goes through the same code path and is covered by tests.

**New.** `MultiMonitor/`: `MonitorPlan.Build` (pure: which windows for which monitors; modes Main, Independent, Panorama), `PanoramaMath` (union, gaps, aspect-correct placement, per-monitor slices, honest limits), `DisplayRecovery.Diff` (keep, move, add, remove windows by id), `SharedPlayback` (shared shuffle), `MonitorSession` (owns the windows; one failing window never stops the others), `MonitorsView` (the Monitors tab: layout drawn from real Windows positions, name, resolution, refresh rate, main flag, per-monitor mode and video list, panorama selection, saved settings of unplugged monitors). Settings gained `MonitorMode`, `SharedShuffle`, `Monitors`, `PanoramaMonitors`; old files keep their meaning (`AllMonitors`).

**Display recovery.** Plug, unplug, resolution change and main-display change are handled by re-planning after the display settles (1.5 s) and changing only what differs; resume from sleep re-checks too. If no window is left the saver ends. Sleep, lock and sign-out still end the saver, as before.

**Panorama.** One window over the union of the chosen monitors, one decoder, video scaled to cover (or fit) without stretching. Gaps between offset monitors are hidden parts of the picture; bezels are not compensated; different DPI scaling may soften one monitor. It is not a per-monitor synchronised multi-player.

**Verification.** Unit tests over mocked monitor lists only. **Not verified:** any physical multi-monitor setup, hot-plug, wake with changed displays, mixed DPI, or panorama on real displays.

## Milestone: Three-panel Widget Studio and the Playback-tab bug (base b68fbdc)

**Playback tab.** Cause not reproduced by reading the code, so the fix is two-part. (1) The app-level handler for unhandled UI exceptions called `Shutdown(1)` in every mode; in the settings window that asks the window to close, and the window's "keep running in the tray" logic turns that into Hide plus the "still running in the notification area" notice, which is exactly the reported symptom (a hidden crash disguised as a close). In settings, gallery and trial modes the exception is now logged and shown in a message box and the app keeps running; only the screen-saver modes still exit. (2) A new `/tabtest` mode opens the real settings window on Windows CI, shows every tab twice and fails on any exception, closing or hiding; its result is `5-tabtest.txt` in the live reports. If the Playback tab was throwing, that report now names the exception. Tab selection itself only changes the tab (the only SelectionChanged handler ignores events bubbling from controls inside tabs).

**Three panels.** Left: gallery (search, categories, favourites, one card per widget type; only the cards scroll). Centre: the live preview, the toolbar (Undo, Redo, Test, panel toggles) and Clean Mode banner. Right: the inspector with a title naming the selected widget; its settings come first and the layout profile, displays and Clean Mode controls sit in a section at the bottom. Panels resize with splitters, can be hidden, and `StudioLayout.Fit` shrinks them (never below a minimum) so the preview stays wide when the window is small. Adding a style closes the popup, selects the new widget and scrolls the inspector to its settings (and reveals it if hidden). Stage, drag, resize, undo, profiles, themes, per-monitor layouts, import/export and save/test code is unchanged. The first time the Widgets tab opens, a window smaller than 1700x940 grows (within the work area) to give the preview room.

**Verification.** Unit tests for the panel arithmetic, inspector labels, launch mode and the gallery inside a narrow panel; the Windows `/tabtest` reports the measured preview and column sizes. **Not verified:** how any of it looks on a real PC (visual polish, DPI scaling, glass rendering), or that the Playback tab no longer misbehaves on the user's own data.

**Playback tab bug: root cause found (from the user's screenshot).** `'System.Windows.Style' is not a valid value for property 'BorderBrush'`: the video rows in the Playback tab used `{DynamicResource Hairline}` as a border colour, but `Hairline` is a Border style. It only throws when a row is drawn, so CI (no downloaded videos) never saw it, and the crash handler's Shutdown then hid the window. Fixed with the `Line` brush. `ResourceUsageTests` scans every XAML and `SetResourceReference` use so a style used as a brush, or a missing brush, fails the build.

## UI pass: Playback tab and Widget Studio (base 3efe50f)
**Playback.** Two balanced columns of full-width glass cards (no per-card widths, no empty right half); one shared label column per card, sliders that stretch, a value pill for each slider, a framed transition preview with a primary "Play preview" button, and the video list as rounded rows. Controls, names and handlers are unchanged. **Widget Studio.** Pill filter chips and toggles (new `ChipRadio` / `ChipCheck` styles), a search box with a placeholder, taller gallery cards with an accent count pill and a hover lift, glass panels, a primary "Test on screen saver" button, a rounded shadowed preview frame, accent-bar section headers in the inspector. `ResourceUsageTests` now also checks every resource key used in XAML exists. **Not verified:** how any of this looks on a real screen (spacing, DPI, Light theme); I cannot see the rendered window.

## Screen saver input policy (mouse movement)

- Mouse movement never ends the saver (removed from `ScreenSaverWindow` and from the video page). Keys (Escape included), clicks, wheel and touch still do.
- Media/volume keys never end it. Elements marked `InputRules.KeepAlive` (WPF) or `data-keep-alive` (page) keep clicks from ending it. No such controls exist yet.
- Verified by unit tests and CI only; not tested on a real PC.

## Dynamic Studio upgrade (desktop mode, Play/Pause sync, artwork, gradients, cursor)

- **Desktop Mode** (own switch, independent of Screensaver Mode, which is the old `Enabled`): the Island lives in the tray process as a borderless, topmost, non-activating tool window sized to the Island only. It has no keyboard handling, hides while the screensaver runs (named mutex) and for full-screen apps/games, and is started/stopped from Dynamic Studio or the tray menu. "Start with Windows" in Dynamic Studio is the same setting as on the Settings tab.
- **Play/Pause**: the command is chosen from the session's *fresh* state at send time (`PlayPauseDecision`); after a command the service re-reads several times and never lets an older answer replace a newer one. Failures are shown on the Island.
- **Artwork**: read from the session thumbnail, kept per track, retried when it arrives late, decoded once and shared; the placeholder only shows when the source has none.
- **Gradients**: 10 presets, custom colours, direction, border/shadow, saved styles; text colour and an automatic scrim keep it readable (tested).
- **Cursor**: shows while the mouse moves, hides after 2.5 s idle (video page and window); never ends the saver.
- Verified by unit tests and CI only; not tested on a real PC.

## Dynamic Island correction milestone

Root causes found by reading the code:
- **Screensaver Mode showed nothing by default**: the Island start-up refused to run while the widgets' *Clean Mode* was on, and Clean Mode is on by default. The Island no longer depends on it.
- **Play/Pause**: commands were sent to "the first session with this app name" (two sessions of one app share a name) and the state used was the last one drawn. Every session now has its own id, commands go to the listed session object, and Play/Pause is decided from the session's state at the moment of the press.
- **Artwork**: the placeholder glyph was never part of the visual tree, artwork that arrived late was retried only a few times; both fixed (retry schedule, one decode per picture).
- **Desktop window**: the window had a transparent margin for the shadow that could catch clicks; the desktop window is now exactly the Island's size with no outer shadow, never activates (also on click), and has no keyboard handling.
- **Resizing**: one scale transform on the whole Island (everything inside scales); a corner grip and Ctrl+wheel resize it live; bars use proportional columns, not measured pixels.
- **Cursor**: the app now also watches the pointer itself and tells the video page, instead of depending on the page receiving mouse events.
- New: 10-second back/forward, seek, per-app volume (Windows audio sessions), `/mediatest` support probe.

## Island redesign, lyrics and global shortcut

- **Design**: rendered pictures of every preset (compact and expanded) are produced by a test in CI and were reviewed; round glossy buttons with hover/press states, an equalizer, 10-second skip glyphs, a spring expand/collapse, a pill-shaped compact view, gradient plus automatic contrast scrim.
- **Lyrics** (`Lyrics.cs`, `LyricsPanel.cs`): source is lrclib.net (free, no key; its docs ask clients to identify themselves with a User-Agent and to honour Retry-After; the docs state no licence or terms for the data, and the lyrics are community-contributed). Only a result whose title AND artist match is shown; timestamps are followed only when the recording length is within 3 s of the playing track; otherwise plain text; per-track cache; answers for an earlier track are discarded; nothing is written to disk. The song's title, artist, album and length are sent to lrclib.net only while the expanded Island has lyrics switched on.
- **Shortcut** (`IslandShortcut.cs`): RegisterHotKey on a message-only window (cannot take focus), default Ctrl+Alt+Space, conflict reported (error 1409 or other) with the old shortcut kept, saved in dynamic-island.json, recorder in Dynamic Studio. The tray process owns it and signals a running saver through a named event; a saver without a tray registers it itself. Modifier keys of the shortcut no longer end the saver.
- Verified by unit tests, rendered pictures and CI only; not tested on a real PC.

## Lyrics engine, Urdu script and artwork theme

- **Sources** (`LyricsProviders.cs`): LRCLIB (works, no key), an optional LRCLIB-compatible server (https only), Musixmatch official API (needs the user's own key, stored encrypted with Windows DPAPI, never written in plain text or logged; its lyrics are never kept on disk). Tried in that order; "not found" is reported only after every enabled source answered, a source that could not be reached gives a retryable error instead.
- **Matching** (`Lyrics.cs`, `LyricsMatching.cs`): several readings of the browser title (Artist - Song, Song | Film | Singer | Label, From "Film" tags, label channels such as T-Series ignored as artists), Roman variants of Devanagari/Gurmukhi/Urdu names, a confidence score (title, artist, album, length), borderline results offered as "possible matches", manual title/artist correction, per-track cache.
- **Scripts** (`Transliteration.cs`): local, rule-based plus word lists; Devanagari and Gurmukhi to Urdu or Roman, Urdu to Roman (approximate), Roman Hindi to Urdu (approximate); lines and timestamps kept; switching never refetches.
- **Artwork theme** (`ArtworkPalette.cs`, `ArtworkThemes.cs`): artwork shrunk to 48 px, deterministic k-means (6 clusters), dominant and accent chosen by share and vibrancy, deepened until white text has contrast; palette cached per picture; colours fade over 0.65 s; a hand-picked gradient switches the theme off.
- CI also runs a live probe (`7-lyrics-live.txt`): LRCLIB found 17 of 17 sample songs. Not verified: Musixmatch (no key), real Chrome/YouTube sessions, native-reader review of the Urdu.

## Three fixes after real-PC feedback (grey theme, collapsing chips, free lyrics)

- **Grey Island, two causes.** (1) Settings from builds before the artwork theme treated "a gradient was ever chosen" as "theme off": a one-time settings migration (`Revision` 2) now turns it on; picking a gradient by hand afterwards still switches it off. (2) `IslandView.Update` stored the new session AFTER switching the theme, and a theme switch can rebuild the Island, whose rebuild calls `Update` with the stored (old) session: the nested call recomputed the old track's theme and overwrote the new one. The state is now stored first. Tests: `ArtworkThemeRuntimeTests`.
- **Chips collapsing the Island.** The lyrics chips handled only the mouse release; the press bubbled to the Island, which started a drag, captured the mouse and treated the release as a background click. The press is now handled by the chip, and the window ignores presses on clickable things. Tests click the real chips (`LyricsChipClickTests`).
- **Free lyrics.** LRCLIB remains the only working free source: native-script titles such as `GUZARISH (गुज़ारिश)` are now searched too. ChartLyrics (free, no key) was implemented and then REMOVED: its documented endpoint answers HTTP 404 from CI. lyrics.ovh was not added: it documents no terms. A local `.lrc`/`.txt` file can be imported per song (Import button when nothing is found, and in Dynamic Studio); it wins over online sources and survives restarts.

## Lyrics repositories, not-found handling, collapsed lyric line

**Repositories checked (READMEs read, nothing invented):**
- `shani-go/shanigo-lyrics-corpus-public`: 34 public-domain / openly licensed texts (English, Spanish, Catalan, Japanese, Mandarin, Arabic) with per-song rights records. A language-tool test corpus; no Hindi, Urdu or Punjabi, no popular songs. Not imported.
- `kennethyork/PubDomainOnly`: 1,347 US public-domain songs (1928 or earlier) plus 3,653 CC0 newly written, partly template-generated songs. Nothing a media player would be playing; not imported (it would only add noise and false matches).
- LRCLIB itself stays the main free source. No openly licensed dataset found covers modern Hindi/Urdu/Punjabi songs; copyrighted lyrics are not copied from anywhere. Songs missing everywhere can be added with **Import .lrc**.

**Not found / searching:** a whole search now stops after 30 s with a retryable "took too long" error (previously a stalled source could leave "Searching" up to MaxRequests x 8 s); a "not found" is no longer remembered for the session and is asked again after 10 minutes; Retry, Fix song and Import remain.

**Collapsed Island:** with *Show the current lyric line instead of the title when collapsed* (default on), the synced line being sung (in the chosen script) replaces the title in the compact pill; the title returns when lyrics are off, not found, unsynced, in a gap, or for a sample. Same non-blocking service call as the expanded view.

## Independent width/height and fully customisable lyrics text

**Sizes.** Before, the grip and Ctrl+wheel changed one uniform scale. Now the grip changes the width (sideways) and the lyrics height (up/down) on their own; Shift+drag and Ctrl+wheel still scale everything together. Dynamic Studio > Look has sliders for expanded width (300-760), lyrics height (60-420), collapsed width (200-560) and collapsed extra height (0-40), plus "Reset sizes". Values are saved (`ExpandedWidth`, `LyricsHeight`, `CompactWidth`, `CompactExtraHeight` in dynamic-island.json; 0 = the preset's own width) and clamped on load. Without lyrics there is no taller part of the expanded Island, so the vertical drag only applies while lyrics are shown (the collapsed height slider always works).

**Lyrics text.** New `LyricsText` settings: font, Urdu font, size 10-40, weight, italic, alignment, line spacing, current/other line colours, other-line opacity, 0-4 lines around the current one (limited to what fits in the lyrics height), soft shadow, fade-in, panel background strength, with "Reset lyrics text" and a preview in Studio that uses clearly labelled sample words (never a real song, never in the Island). Bad values fall back to the automatic look.

**Verified by CI:** compiled and unit tests only. **Not verified:** the grip drag with a real mouse, how fonts render on your PC, and the Studio layout by eye.

## Favourites (save + free copy) and the YouTube ad helper

**Heart button.** The Island has a heart (compact and expanded; switch off in Dynamic Studio). It saves the playing song (title, artist, album, source, length, time) to `favourites.json` and, with *Download a free copy automatically* on, searches for a free copy and downloads it in the format chosen on the new **Favourites** tab (Any, OGG, Opus, MP3, FLAC, WAV, WebM, MP4; "allow other formats" decides what happens when the chosen one does not exist). A `<name>.details.json` with the song details, licence, author and attribution is written next to the file.

**What is deliberately NOT done.** Nothing is downloaded from YouTube, Spotify or any other streaming service: that breaks their terms and copyright, and the Island is never given the page address. The only source is Wikimedia Commons, only files with a licence `LicensePolicy` allows, https only, size and SHA-1 checked, and the title/artist must match strictly (`MatchScorer`, 80+). Most popular songs have no free copy; they stay saved with a "Find a free copy" button and a reason.

**Ads.** Windows media sessions do not say when YouTube shows an ad, so the Island cannot know by itself. An optional Chrome/Edge helper extension (unpacked from the app, nothing is sent anywhere but 127.0.0.1) reports "ad playing / skip button available" and presses YouTube's OWN Skip button when asked (or automatically). The Island shows "Advertisement" and a **Skip ad** button. It cannot skip ads YouTube does not let anyone skip and it does not block ads. The local listener is off until switched on; it accepts one POST, needs a custom header (only extensions may send it), refuses web-page origins and other host names, and limits the body to 4 KB.

**Verified by CI:** compiled; store, picker, Commons parsing/ranking, downloader (checksum, size, licence, https, no overwrite), service (toggle, auto-download, retry, no-copy), bridge rules (also over a real loopback socket), extension unpacking, Island heart/ad notice, the Favourites tab layout audit, and the extension's ad logic (`tests/extension/adlogic.test.js`, node). **Not verified:** the extension inside a real Chrome on YouTube (YouTube can rename its page elements), a real Commons download, and how the heart looks on your PC.

## Favourites follow-up, bigger heart, collapsed lyric style, empty-lyrics auto-close

- **Downloads.** A second free source was added: audio on the Internet Archive with a Creative Commons / public-domain licence address (no licence address = skipped; non-commercial and no-derivatives refused; strict title/artist match; sample files and path tricks ignored). Each favourite card now has **I have this file...** (copies a file you own into the favourites folder and links it), and the heart's tooltip says what happened (looking, downloaded, none found). Streaming services are still not used.
- **Heart** is larger (compact 21 px glyph in a 34 px button; expanded 24 px in 40 px).
- **Collapsed lyric line** has its own settings in Dynamic Studio > Lyrics: size (11-30, default 17, was the title's 13), font, weight, italic, colour. The song title keeps its normal look.
- **Empty lyrics.** With *Close the lyrics area when a song has no lyrics* (default on) the lyrics area closes for songs where every source found nothing (or instrumentals) and reopens on the next song with lyrics. It stays open while searching and on errors (Retry).
- **Verified by CI:** compiled, unit tests, layout audit. **Not verified:** real Internet Archive downloads and how the new sizes look on your PC.

## Drift (new name), Favourites tabs by mood and genre, clearer connection errors

- **Name.** The product is now called **Drift** everywhere a person can see it (window titles, header, tray, messages, file dialogs, extension name, file properties). The internal names were deliberately kept for now so nothing already set up on a PC breaks: the file names `AeroScape.exe` / `.scr`, the Start-with-Windows entry, the installer, the single-instance names and the repository name. They can be renamed in one separate step with a migration.
- **Favourites tabs.** Tabs All, Sad, Romantic, Happy, Party, Chill, Energetic, Devotional, Unsorted (each with a count) and a Genre filter. Each song is sorted when the heart is pressed: first from its title, album and lyrics (English, Roman Urdu/Hindi, Urdu and Hindi script words, whole words only), then refined with tags from MusicBrainz (free, strict title/artist match, one request a second). It is a guess; every card has Mood and Genre pickers, and a choice made by the user is never overwritten.
- **Connection errors.** A failed search now says the real reason (DNS, TLS, proxy, timeout...) and what to check, and the Favourites tab has a **Test connection** button (the same report as in Settings).
- **Not verified:** MusicBrainz and the free sources against the live sites, and how the mood guesses fare on real songs.

## Drift Audio Studio (Equalizer + Live Visualizer)

- **Where.** A new top-level **Audio Studio** tab in Settings (Equalizer and Visualizer sub-tabs). The Music Widget, Island media controls, lyrics and favourites are untouched; the only Island change is an optional mini visualizer (off by default, Audio Studio > Visualizer > Show in the Dynamic Island) that appears in the expanded Island.
- **Equalizer (what is real).** 10 bands (31 Hz - 16 kHz, +/-12 dB), preamp, automatic headroom, 9 built-in presets, custom presets (create, rename, delete, reset), on/off switch. The filters are real peaking biquads and process audio **played by Drift Player** (a file you pick, or a pink-noise test sound) through WASAPI.
- **System-wide equalization is NOT implemented.** Windows has no supported way to change other apps' sound without an audio driver (an APO) or a virtual audio device, and Drift installs neither and changes no system settings. The safe alternative is **Export for Equalizer APO**: Drift writes a text file in Equalizer APO's format that the user can import into Equalizer APO themselves (installed separately by the user). Drift only reads the registry to find APO's folder and never edits APO's own files.
- **Visualizer.** WASAPI loopback (read-only tap on what the default playback device plays), 2048-point FFT with a Hann window, analysed in memory only: no audio is recorded, saved or sent. Capture runs only while a visualizer is visible. Eight styles, sensitivity, smoothing, frequency range, speed, colour mode, artwork colours, beat reaction, FPS cap / power saver, mini (Island) and fullscreen modes.
- **Settings** are saved to `audio-studio.json` (atomic write; a damaged file is kept as `.bad`).
- **Verified by CI only if the run is green:** compile, unit tests for EQ processing (gain at band centres, bypass is bit-exact, preamp, clipping), FFT and band mapping, presets, persistence, the loopback service with a fake device, rendering of all styles to a bitmap, layout audit.
- **Not verified on a real PC:** real loopback capture from speakers or headphones, real playback through Drift Player, how the styles look and perform, Equalizer APO import.
