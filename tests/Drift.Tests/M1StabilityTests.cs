using System.IO;
using System.Text.Json;
using Drift.Appearance;
using Drift.Audio;
using Drift.Dynamic;
using Drift.Favourites;
using Drift.Library;
using Drift.Playback;
using Xunit;

namespace Drift.Tests;

/// <summary>Holds a file open with no sharing, the way another process or an antivirus scan can hold it for a moment.</summary>
internal sealed class HeldFile : IDisposable
{
    private FileStream? _stream;

    public HeldFile(string path) => _stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    public void Release()
    {
        _stream?.Dispose();
        _stream = null;
    }

    public void Dispose() => Release();
}

/// <summary>Replaces the wait between read retries on this test's thread only (reads are synchronous), so tests do not sleep.</summary>
internal sealed class RetryPauses : IDisposable
{
    public RetryPauses(Action<int>? onPause = null) => StoredFile.PauseOverrideForThisThread = ms =>
    {
        Count++;
        onPause?.Invoke(Count);
    };

    public int Count { get; private set; }

    public void Dispose() => StoredFile.PauseOverrideForThisThread = null;
}

internal static class M1Folders
{
    public static string New()
    {
        string p = Path.Combine(Path.GetTempPath(), "drift-m1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(p);
        return p;
    }

    public static void Delete(string folder)
    {
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

// ---------------------------------------------------------------- P0-1: the shared safe read

public sealed class StoredFileTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public void Dispose() => M1Folders.Delete(_folder);

    [Fact]
    public void AMissingFile_IsReportedAsMissing_WithoutRetrying()
    {
        using var pauses = new RetryPauses();
        Assert.Equal(StoredFileState.Missing, StoredFile.Read(Path.Combine(_folder, "none.json")).State);
        Assert.Equal(0, pauses.Count);
    }

    [Fact]
    public void ALockedFile_IsTriedAgain_ThenReportedUnreadable_NotDamaged()
    {
        string path = Path.Combine(_folder, "a.json");
        File.WriteAllText(path, "{\"x\":1}");
        using var pauses = new RetryPauses();
        using var held = new HeldFile(path);

        StoredFileRead read = StoredFile.Read(path);

        Assert.Equal(StoredFileState.Unreadable, read.State);
        Assert.Equal(StoredFile.Attempts - 1, pauses.Count);
        held.Release();
        Assert.Equal("{\"x\":1}", File.ReadAllText(path)); // untouched
        Assert.False(File.Exists(path + ".bad"));
    }

    [Fact]
    public void AFileThatIsFreedWhileRetrying_IsRead()
    {
        string path = Path.Combine(_folder, "a.json");
        File.WriteAllText(path, "{\"x\":2}");
        var held = new HeldFile(path);
        using var pauses = new RetryPauses(n => { if (n == 2) held.Release(); });

        StoredFileRead read = StoredFile.Read(path);

        Assert.Equal(StoredFileState.Read, read.State);
        Assert.Equal("{\"x\":2}", read.Text);
    }

    [Fact]
    public void AStandInFromAFailedRead_MayOnlyBeSavedWhenTheFileHasGone()
    {
        string path = Path.Combine(_folder, "a.json");
        File.WriteAllText(path, "real data");
        object standIn = StoredFile.MarkUnreadable(new object(), path);
        using var pauses = new RetryPauses();

        Assert.False(StoredFile.MaySave(standIn, path, "a.json"));
        Assert.True(StoredFile.MaySave(new object(), path, "a.json")); // a normally loaded object is not affected
        File.Delete(path);
        Assert.True(StoredFile.MaySave(standIn, path, "a.json"));
        Assert.False(StoredFile.IsFromFailedRead(standIn));
    }

    [Fact]
    public void ASecondDamagedFile_DoesNotOverwriteTheFirstDamagedCopy()
    {
        string path = Path.Combine(_folder, "a.json");
        File.WriteAllText(path, "first damage");
        StoredFile.KeepDamagedCopy(path, move: true);
        File.WriteAllText(path, "second damage");
        StoredFile.KeepDamagedCopy(path, move: true);

        Assert.Equal("second damage", File.ReadAllText(path + ".bad"));
        string[] older = Directory.GetFiles(_folder, "a.json.bad-*");
        Assert.Single(older);
        Assert.Equal("first damage", File.ReadAllText(older[0]));
    }
}

// ---------------------------------------------------------------- P0-1: each store keeps the user's data

[Collection("SettingsFolder")]
public sealed class SettingsStoreLockTests : IDisposable
{
    private readonly string _original = SettingsStore.FolderPath;
    private readonly string _folder = M1Folders.New();

    public SettingsStoreLockTests() => SettingsStore.FolderPath = _folder;

    public void Dispose()
    {
        SettingsStore.FolderPath = _original;
        M1Folders.Delete(_folder);
    }

    private static void SaveRealSettings() =>
        Assert.True(SettingsStore.Save(new SaverSettings { Volume = 0.25, Muted = false, Shuffle = true, VideoPaths = { @"C:\videos\mine.mp4" } }));

    [Fact]
    public void ALockedSettingsFile_IsNeverReplacedByDefaults()
    {
        SaveRealSettings();
        string before = File.ReadAllText(SettingsStore.FilePath);
        using var pauses = new RetryPauses();
        using (new HeldFile(SettingsStore.FilePath))
        {
            SaverSettings loaded = SettingsStore.Load();
            Assert.Empty(loaded.VideoPaths); // defaults while the file is busy...
            Assert.False(SettingsStore.Update(s => s.Volume = 0.9)); // ...which are refused, not written over the real file
            Assert.False(SettingsStore.Save(loaded));
        }

        Assert.Equal(before, File.ReadAllText(SettingsStore.FilePath));
        Assert.False(File.Exists(SettingsStore.FilePath + ".bad")); // a busy file is not "damaged"
        SaverSettings after = SettingsStore.Load();
        Assert.Equal(0.25, after.Volume);
        Assert.Equal(new[] { @"C:\videos\mine.mp4" }, after.VideoPaths);
        Assert.True(SettingsStore.Update(s => s.Volume = 0.5)); // once readable, changes save again
        Assert.Equal(0.5, SettingsStore.Load().Volume);
    }

    [Fact]
    public void ASettingsFileThatIsBusyForAMoment_IsReadOnRetry()
    {
        SaveRealSettings();
        var held = new HeldFile(SettingsStore.FilePath);
        using var pauses = new RetryPauses(n => { if (n == 1) held.Release(); });

        SaverSettings loaded = SettingsStore.Load();

        Assert.Equal(0.25, loaded.Volume);
        Assert.True(SettingsStore.Save(loaded));
    }

    [Fact]
    public void DamagedSettings_StillFallBackToDefaults_AndAreKept()
    {
        File.WriteAllText(SettingsStore.FilePath, "{ not json");
        SaverSettings loaded = SettingsStore.Load();
        Assert.Empty(loaded.VideoPaths);
        Assert.Equal("{ not json", File.ReadAllText(SettingsStore.FilePath + ".bad"));
        Assert.True(SettingsStore.Save(loaded)); // damaged text holds nothing to protect, so defaults may be saved
    }
}

[Collection("IslandStore")]
public sealed class IslandStoreLockTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public IslandStoreLockTests() => IslandStore.FolderOverride = _folder;

    public void Dispose()
    {
        IslandStore.FolderOverride = null;
        M1Folders.Delete(_folder);
    }

    [Fact]
    public void ALockedIslandFile_IsNotOverwritten_ByTheStandInSettings()
    {
        IslandSettings real = IslandStore.Load();
        real.PositionX = 0.2;
        real.Enabled = !real.Enabled;
        Assert.True(IslandStore.Save(real));
        string before = File.ReadAllText(IslandStore.FilePath);
        using var pauses = new RetryPauses();
        IslandSettings standIn;
        using (new HeldFile(IslandStore.FilePath))
        {
            standIn = IslandStore.Load();
        }

        standIn.PositionX = 0.9;
        Assert.False(IslandStore.Save(standIn)); // even after the file is free again: this object holds defaults, not the user's settings
        Assert.Equal(before, File.ReadAllText(IslandStore.FilePath));
        Assert.Equal(0.2, IslandStore.Load().PositionX, 3);
    }
}

public sealed class FavouriteStoreLockTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public void Dispose() => M1Folders.Delete(_folder);

    [Fact]
    public void FavouritesThatCouldNotBeRead_AreNotLost_AndNewOnesAreAddedToThem()
    {
        string path = Path.Combine(_folder, "favourites.json");
        var first = new FavouriteStore(path);
        first.Add(FavouriteEntry.From(FavFixtures.Song("One")));
        first.Add(FavouriteEntry.From(FavFixtures.Song("Two")));
        using var pauses = new RetryPauses();

        var held = new HeldFile(path);
        var store = new FavouriteStore(path); // started while the file was busy
        Assert.Empty(store.Items);
        store.Add(FavouriteEntry.From(FavFixtures.Song("Three"))); // must not replace One and Two with just Three
        held.Release();
        Assert.Equal(new[] { "One", "Two" }, new FavouriteStore(path).Items.Select(i => i.Title).OrderBy(t => t));

        store.Add(FavouriteEntry.From(FavFixtures.Song("Four"))); // the file is readable now: the real list comes back first

        Assert.Equal(new[] { "Four", "One", "Three", "Two" }, store.Items.Select(i => i.Title).OrderBy(t => t));
        Assert.Equal(new[] { "Four", "One", "Three", "Two" }, new FavouriteStore(path).Items.Select(i => i.Title).OrderBy(t => t));
        Assert.False(File.Exists(path + ".bad"));
    }
}

public sealed class LibraryIndexLockTests : IDisposable
{
    private readonly string _root = M1Folders.New();

    public void Dispose() => M1Folders.Delete(_root);

    private static StoredVideo Video(string id) => new() { Id = id, Title = id, FileName = id + ".webm", SizeBytes = 10 };

    private string IndexPath => Path.Combine(_root, "index.json");

    private string[] IdsOnDisk() =>
        JsonSerializer.Deserialize<List<StoredVideo>>(File.ReadAllText(IndexPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!
            .Select(v => v.Id).OrderBy(i => i).ToArray();

    [Fact]
    public void ALockedIndex_IsNotReplaced_AndIsMergedBeforeTheNextChange()
    {
        var first = new LibraryStore(_root);
        first.Add(Video("a"));
        first.Add(Video("b"));
        using var pauses = new RetryPauses();

        var held = new HeldFile(IndexPath);
        var store = new LibraryStore(_root); // the index was busy at start
        store.Add(Video("c")); // must not write an index that lists only "c"
        held.Release();
        Assert.Equal(new[] { "a", "b" }, IdsOnDisk());

        store.Add(Video("d"));
        Assert.Equal(new[] { "a", "b", "c", "d" }, IdsOnDisk());

        store.Remove("b"); // a removal after recovery is not undone by the merge
        Assert.Equal(new[] { "a", "c", "d" }, IdsOnDisk());
    }

    [Fact]
    public void ADamagedIndex_IsKeptAsACopy()
    {
        File.WriteAllText(IndexPath, "[ not json");
        var store = new LibraryStore(_root);
        store.Add(Video("a"));
        Assert.Equal("[ not json", File.ReadAllText(IndexPath + ".bad"));
        Assert.Equal(new[] { "a" }, IdsOnDisk());
    }
}

public sealed class AppearanceAndAudioStoreLockTests : IDisposable
{
    private readonly string _folder = M1Folders.New();

    public void Dispose() => M1Folders.Delete(_folder);

    [Fact]
    public void ALockedAppearanceFile_IsNotOverwrittenWithDefaults()
    {
        string path = Path.Combine(_folder, "appearance.json");
        Assert.True(new AppearanceStore(path).Save());
        File.WriteAllText(path, File.ReadAllText(path) + " "); // a recognisable version of the user's file
        string before = File.ReadAllText(path);
        using var pauses = new RetryPauses();
        AppearanceStore standIn;
        using (new HeldFile(path)) standIn = new AppearanceStore(path);

        Assert.False(standIn.Save());
        Assert.Equal(before, File.ReadAllText(path));
        Assert.True(new AppearanceStore(path).Save()); // a store that read the file saves normally
    }

    [Fact]
    public void ALockedAudioStudioFile_IsNotOverwrittenWithDefaults()
    {
        string path = Path.Combine(_folder, "audio-studio.json");
        var real = new AudioStudioStore(path);
        real.Settings.Equalizer.PreampDb = -4;
        real.Save();
        string before = File.ReadAllText(path);
        using var pauses = new RetryPauses();
        AudioStudioStore standIn;
        using (new HeldFile(path)) standIn = new AudioStudioStore(path);

        standIn.Save();
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal(-4, new AudioStudioStore(path).Settings.Equalizer.PreampDb, 3);
    }
}

// ---------------------------------------------------------------- P1-1: media sessions from several threads

public sealed class MediaSessionConcurrencyTests
{
    [Fact]
    public void TheSessionTable_IsNeverSeenHalfRebuilt()
    {
        var table = new SessionTable<int>();
        string[] ids = Enumerable.Range(0, 40).Select(i => "app" + i).ToArray();
        table.Replace(ids.Select((id, i) => new KeyValuePair<string, int>(id, i)));
        var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var start = new Barrier(5); // a fixed amount of work per thread, all started together: the same race on a slow or a fast machine
        var writer = new Thread(() =>
        {
            start.SignalAndWait();
            for (int r = 0; r < 3_000; r++) table.Replace(ids.Select((id, i) => new KeyValuePair<string, int>(id, i)));
        });
        Thread[] readers = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
        {
            start.SignalAndWait();
            for (int r = 0; r < 3_000; r++)
            {
                foreach (string id in ids)
                {
                    if (!table.TryGet(id, out int v) || v != Array.IndexOf(ids, id)) problems.Add(id);
                }
            }
        })).ToArray();

        foreach (Thread t in readers.Append(writer)) t.Start();
        foreach (Thread t in readers.Append(writer)) t.Join();
        Assert.Empty(problems); // the old Clear-then-refill let a command miss a session that was there all along
    }

    [Fact]
    public void TheArtworkCache_TakesReadsWritesAndCleanUpFromManyThreads()
    {
        var cache = new SessionArtCache<string>();
        using var start = new Barrier(6); // a fixed amount of work per thread, all started together: the same race on a slow or a fast machine
        Thread[] workers = Enumerable.Range(0, 6).Select(n => new Thread(() =>
        {
            start.SignalAndWait();
            for (int i = 1; i <= 20_000; i++)
            {
                string id = "s" + (i % 50);
                cache.Set(id, id);
                _ = cache.Get(id);
                if (n == 0 && i % 7 == 0) cache.KeepOnly(new HashSet<string>(Enumerable.Range(0, 25).Select(k => "s" + k)));
            }
        })).ToArray();

        foreach (Thread t in workers) t.Start();
        foreach (Thread t in workers) t.Join(); // a plain Dictionary throws or corrupts itself here
        cache.KeepOnly(new HashSet<string> { "s1" });
        Assert.Equal("s1", cache.Get("s1"));
        Assert.Equal(1, cache.Count);
    }

    private sealed class CountingBackend : IMediaSessionBackend
    {
        private int _now;
        public int MostAtOnce;
        public int Lists;

        public async Task<IReadOnlyList<MediaSessionInfo>> ListAsync()
        {
            int n = Interlocked.Increment(ref _now);
            InterlockedMax(ref MostAtOnce, n);
            Interlocked.Increment(ref Lists);
            await Task.Delay(15).ConfigureAwait(false);
            Interlocked.Decrement(ref _now);
            return new[] { DynamicFixtures.Session("Spotify.exe") };
        }

        public Task<CommandResult> SendAsync(string sessionId, MediaCommand command, TimeSpan position, double level = 0) => Task.FromResult(CommandResult.Sent);

        private static void InterlockedMax(ref int target, int value)
        {
            int seen;
            while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen)
            {
            }
        }
    }

    [Fact]
    public async Task PollsCommandsAndRefreshes_NeverListTheBackendTwiceAtOnce()
    {
        var backend = new CountingBackend();
        var service = new MediaSessionService(backend, TimeSpan.Zero);
        await service.RefreshAsync();
        MediaSessionInfo session = service.Poll(DateTime.MinValue)[0];

        var work = new List<Task>();
        for (int i = 0; i < 6; i++)
        {
            work.Add(service.SendAsync(session, MediaCommand.Next)); // each one queues five refreshes
            work.Add(service.RefreshAsync());
            service.Poll(DateTime.UtcNow);
        }

        await Task.WhenAll(work);
        for (int i = 0; i < 200 && backend.Lists < 30; i++)
        {
            service.Poll(DateTime.UtcNow);
            await Task.Delay(20);
        }

        await Task.Delay(2600); // the refreshes after the commands finish
        Assert.True(backend.Lists >= 30, $"only {backend.Lists} listings ran");
        Assert.Equal(1, backend.MostAtOnce);
    }
}

// ---------------------------------------------------------------- P1-2: safe mode and the WebM catalogue

public sealed class SafeModePlayerChoiceTests
{
    private static PlaylistEntry Entry(string file) => new(file, Path.Combine(@"C:\videos", file), file, "", true);

    [Fact]
    public void TheBuiltInWebMCatalogue_KeepsTheWebPlayerInSafeMode()
    {
        var catalogue = new[] { Entry("aurora.webm"), Entry("coast.webm") };
        Assert.True(CrashGuard.UseSafeMode(CrashGuard.SafeModeAfter));
        Assert.False(SafeModePolicy.StartWithBasicPlayer(catalogue)); // the basic player cannot open WebM: nothing would play
    }

    [Fact]
    public void AMixedPlaylist_KeepsTheWebPlayer_SoTheCatalogueIsNotDropped() =>
        Assert.False(SafeModePolicy.StartWithBasicPlayer(new[] { Entry("mine.mp4"), Entry("aurora.webm") }));

    [Fact]
    public void APlaylistTheBasicPlayerCanPlayWhole_StillUsesItInSafeMode() =>
        Assert.True(SafeModePolicy.StartWithBasicPlayer(new[] { Entry("mine.mp4"), Entry("holiday.mov"), Entry("old.wmv") }));

    [Fact]
    public void AnEmptyPlaylist_DoesNotChooseTheBasicPlayer() =>
        Assert.False(SafeModePolicy.StartWithBasicPlayer(Array.Empty<PlaylistEntry>()));
}

// ---------------------------------------------------------------- P2-1: late stop events from an old output

public sealed class DriftPlayerStopEventTests
{
    [Fact]
    public void ALateStopFromTheOutputThatWasReplaced_DoesNotStopTheNewPlayback()
    {
        using var player = new DriftPlayer(new EqEngine(), new PlayerTap());
        int stops = 0, errors = 0;
        player.Stopped += () => stops++;
        player.Error += _ => errors++;

        int old = player.BeginOutputForTests("first.mp3");
        int now = player.BeginOutputForTests("second.mp3"); // the user picked another file: the first output is closed
        player.OnOutputStopped(old, new InvalidOperationException("closed")); // WasapiOut reports the closed output later

        Assert.True(player.IsPlaying);
        Assert.Equal("second.mp3", player.Title);
        Assert.Equal(0, stops);
        Assert.Equal(0, errors);

        player.OnOutputStopped(now, null); // the file that is playing really ends
        Assert.False(player.IsPlaying);
        Assert.Equal(1, stops);
    }

    [Fact]
    public void Stop_IsReportedOnce_EvenWhenTheClosedOutputReportsItLater()
    {
        using var player = new DriftPlayer(new EqEngine(), new PlayerTap());
        int stops = 0;
        player.Stopped += () => stops++;
        int output = player.BeginOutputForTests("song.mp3");

        player.Stop();
        player.OnOutputStopped(output, null);

        Assert.False(player.IsPlaying);
        Assert.Equal(1, stops);
    }

    [Fact]
    public void AnErrorFromThePlayingOutput_IsStillReported()
    {
        using var player = new DriftPlayer(new EqEngine(), new PlayerTap());
        string? error = null;
        player.Error += e => error = e;
        int output = player.BeginOutputForTests("song.mp3");

        player.OnOutputStopped(output, new InvalidOperationException("device unplugged"));

        Assert.False(player.IsPlaying);
        Assert.Contains("device unplugged", error);
    }
}

// ---------------------------------------------------------------- P2-3: a full disk in any language

public sealed class DiskFullDetectionTests
{
    [Theory]
    [InlineData("Il n'y a pas assez d'espace sur le disque.", unchecked((int)0x80070070))] // ERROR_DISK_FULL, French Windows
    [InlineData("Auf dem Datenträger ist nicht genügend Speicherplatz vorhanden.", unchecked((int)0x80070070))]
    [InlineData("ディスクに十分な空き領域がありません。", unchecked((int)0x80070027))] // ERROR_HANDLE_DISK_FULL
    [InlineData("", 112)]
    public void AFullDisk_IsRecognisedByItsErrorCode_WhateverTheLanguage(string message, int hresult)
    {
        LibraryException e = DownloadManager.WriteFailure(new IOException(message, hresult));
        Assert.Equal(LibraryErrorKind.LowDiskSpace, e.Kind);
        Assert.Equal("The disk filled up during the download.", e.Message);
    }

    [Theory]
    [InlineData("There is not enough space on the disk.", unchecked((int)0x80070020))] // English words, but a sharing violation
    [InlineData("The disk space check failed.", 0)]
    [InlineData("Access to the path is denied.", unchecked((int)0x80070005))]
    public void OtherWriteErrors_AreNotCalledAFullDisk_EvenWithTheWordsInTheMessage(string message, int hresult)
    {
        LibraryException e = DownloadManager.WriteFailure(new IOException(message, hresult));
        Assert.Equal(LibraryErrorKind.Disk, e.Kind);
        Assert.Contains(message, e.Message);
    }
}
