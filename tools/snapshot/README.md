`make-snapshot.ps1` is run by `.github/workflows/snapshot.yml` (on changes here, manually, and weekly). It writes
`src/MacAerialScreenSaver/Library/catalog.resolved.json` from the live Wikimedia API and commits it.
