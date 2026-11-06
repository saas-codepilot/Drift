# Video sources, licences and attribution

## Apple TV Aerial videos: not used

Apple's Aerial videos are copyrighted by Apple. The investigation found no public Apple page that grants permission
to download them for reuse outside Apple's own players. Community tools fetch them from Apple's servers, but that
is not a stated permission, so this app **does not download, bundle or link to Apple's videos**. Personal use is
not treated as a licence, and nothing here assumes one. If Apple publishes terms that allow it, a new source can be
added (see below).

## Built-in source: Wikimedia Commons

Commons hosts freely licensed media. The app only downloads a file when its live licence (read from the Commons
API at download time) is one of: public domain, CC0, CC BY, CC BY-SA. Anything else is refused with a message.
The card shows the author and licence, and **Source page** opens the original file page.

- Terms: <https://commons.wikimedia.org/wiki/Commons:Reusing_content_outside_Wikimedia>
- Videos are downloaded from Wikimedia's servers on request. They are not part of this repository or the app.
- CC BY / CC BY-SA require credit when you *share* the footage. Playing it on your own screen saver is personal
  use; if you redistribute downloaded files, keep the author and licence from the file page.
- Many Commons videos are WebM (VP9). Stock Windows 10 cannot play WebM with MediaElement, so the saver plays
  the library with WebView2 (Chromium). That is why the WebView2 Runtime is needed for the library.

### Known limits of the catalog

- The catalog (`src/MacAerialScreenSaver/Library/catalog.json`) lists titles only. Size, resolution, duration and
  licence are read live from the Commons API (**Refresh sizes and info**). The titles were found by searching Commons
  from a Windows CI machine, filtered to real 1080p or higher, an allowed licence and a sensible size, and CI resolves
  all of them against the real API on every push. Footage is not curated like Apple's: some drone clips are fast or
  shaky. A title that is renamed or removed later shows "no longer available at the source".
- Most files are VP9 WebM. Smooth 4K playback needs a PC that can decode VP9 4K (hardware decode helps). If 4K stutters
  on your laptop, prefer the 1080p clips.

## Adding more sources

1. **A Commons file**: add an item to `catalog.json` with `"sourceId": "commons"` and the file title.
2. **Your own list**: put a `catalog.user.json` next to `settings.json` in `%AppData%\MacAerialScreenSaver\`
   using the same format. Items from `kind: "direct"` sources need a direct URL you are permitted to use.
3. **A new kind of source**: implement `IVideoSource` (`ResolveAsync` returns the download URL, size, resolution,
   duration, licence and author) and register it in `SourceRegistry`. Downloads, progress, resume, verification,
   offline storage and the UI need no changes.

Downloaded videos live in `%AppData%\MacAerialScreenSaver\library\videos\`.

## Sources of the 17 clips added in the catalogue expansion
All are from Wikimedia Commons with download URLs on `upload.wikimedia.org`. The CI snapshot (`catalog.resolved.json`) holds the real size, resolution, SHA-1, author and licence from the live Commons API. Licences: CC BY 3.0 (11), CC BY-SA 4.0 (5), public domain (1). CC BY and CC BY-SA need credit when you share footage. Authors: @shananphotos, Adam Fish, Bert Brothers, Category:Government of the United States, DJJ Adventure, Danny Rest, Dave Halter, G33K L7’D Productions, Giles Laurent, Jeff Folger (Jeff Foliage), Llywelyn2000, Mohammad Usaid Abbasi, Sustainable Living, WalkingKooka.
