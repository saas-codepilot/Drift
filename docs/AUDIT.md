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
- Windows' own preview box in the Screen Saver dialog (`/p`) stays black.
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
