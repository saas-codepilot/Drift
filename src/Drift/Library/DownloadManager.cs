using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Drift.Library;

internal enum DownloadPhase
{
    Preparing,
    Downloading,
    Verifying,
}

internal readonly record struct DownloadProgress(DownloadPhase Phase, long BytesReceived, long TotalBytes, double BytesPerSecond)
{
    /// <summary>0 to 1, or -1 when the total is unknown.</summary>
    public double Fraction => TotalBytes > 0 ? Math.Clamp((double)BytesReceived / TotalBytes, 0, 1) : -1;
}

/// <summary>
/// Downloads one library video at a time: checks the live licence, checks free disk space, streams to a ".part" file
/// (resuming it after a cancel or a dropped connection), verifies size and SHA-1, then moves it into place.
/// Cancelling keeps the ".part" file so the next attempt continues where it stopped.
/// </summary>
internal sealed class DownloadManager
{
    /// <summary>Extra free space required on top of the file itself.</summary>
    public const long SafetyMarginBytes = 200L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly LibraryStore _store;
    private readonly Func<string, long> _freeSpace;

    /// <summary>Seconds without any data before a download is treated as stalled.</summary>
    public int StallSeconds { get; set; } = 45;

    public DownloadManager(HttpClient http, LibraryStore store, Func<string, long>? freeSpace = null)
    {
        _http = http;
        _store = store;
        _freeSpace = freeSpace ?? DefaultFreeSpace;
    }

    private static long DefaultFreeSpace(string folder)
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(folder)) ?? folder;
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            return long.MaxValue; // Unknown: do not block the download on a guess.
        }
    }

    public async Task<StoredVideo> DownloadAsync(
        CatalogItem item,
        IVideoSource source,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new DownloadProgress(DownloadPhase.Preparing, 0, 0, 0));

        ResolvedVideo video = await source.ResolveAsync(item, cancellationToken).ConfigureAwait(false);

        if (!video.LicenseAllowed)
        {
            string name = string.IsNullOrWhiteSpace(video.LicenseName) ? "unknown" : video.LicenseName;
            throw new LibraryException(LibraryErrorKind.LicenseNotAllowed,
                $"This video's licence ({name}) does not allow it to be downloaded by this app, so it was skipped.");
        }

        string extension = LibraryStore.ExtensionFor(video.DownloadUrl, video.Mime);
        string finalPath = _store.FinalPathFor(item.Id, extension);
        string partPath = _store.PartPathFor(item.Id, extension);

        try
        {
            Directory.CreateDirectory(_store.VideosFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LibraryException(LibraryErrorKind.Disk, "The video folder could not be created: " + ex.Message, ex);
        }

        long existing = _store.PartialBytes(item.Id, extension);
        if (video.SizeBytes > 0 && existing > video.SizeBytes)
        {
            DeleteQuietly(partPath);
            existing = 0;
        }

        long needed = video.SizeBytes > 0 ? video.SizeBytes - existing : 0;
        long free = _freeSpace(_store.VideosFolder);
        if (free < needed + SafetyMarginBytes)
        {
            throw new LibraryException(LibraryErrorKind.LowDiskSpace,
                $"Not enough free disk space. This video needs about {VideoSupport.FormatFileSize(needed + SafetyMarginBytes)} free and only {VideoSupport.FormatFileSize(Math.Max(0, free))} is available.");
        }

        if (!(video.SizeBytes > 0 && existing == video.SizeBytes))
        {
            await TransferAsync(video, partPath, existing, progress, cancellationToken).ConfigureAwait(false);
        }

        // Verify.
        long length = new FileInfo(partPath).Length;
        if (video.SizeBytes > 0 && length != video.SizeBytes)
        {
            DeleteQuietly(partPath);
            throw new LibraryException(LibraryErrorKind.Corrupt,
                $"The downloaded file has the wrong size ({length} bytes, expected {video.SizeBytes}). It was deleted; please try again.");
        }

        if (!string.IsNullOrWhiteSpace(video.Sha1))
        {
            progress?.Report(new DownloadProgress(DownloadPhase.Verifying, length, length, 0));
            string actual = await Sha1HexAsync(partPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actual, video.Sha1.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                DeleteQuietly(partPath);
                throw new LibraryException(LibraryErrorKind.Corrupt,
                    "The downloaded file failed its checksum test, so it was deleted. Please try again.");
            }
        }

        try
        {
            File.Move(partPath, finalPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LibraryException(LibraryErrorKind.Disk, "The finished video could not be saved: " + ex.Message, ex);
        }

        var stored = new StoredVideo
        {
            Id = item.Id,
            Title = item.Title,
            SourceId = item.SourceId,
            FileName = Path.GetFileName(finalPath),
            SizeBytes = length,
            Width = video.Width,
            Height = video.Height,
            DurationSeconds = video.DurationSeconds,
            LicenseName = video.LicenseName,
            LicenseUrl = video.LicenseUrl,
            Author = video.Author,
            PageUrl = video.PageUrl,
            Sha1 = video.Sha1,
            DownloadedUtc = DateTime.UtcNow,
        };
        _store.Add(stored);
        AppLog.Info($"Downloaded '{item.Title}' ({length} bytes) from {video.PageUrl}");
        return stored;
    }

    private async Task TransferAsync(ResolvedVideo video, string partPath, long existing, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, video.DownloadUrl);
        if (existing > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existing, null);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            string host = new Uri(video.DownloadUrl).Host;
            AppLog.Error($"Video request to {host} failed:" + Environment.NewLine + NetworkErrorText.Technical(ex), ex);
            throw new LibraryException(LibraryErrorKind.Network, NetworkErrorText.Describe(ex, host) + " Progress so far is kept.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            AppLog.Error("Video request timed out", ex);
            throw new LibraryException(LibraryErrorKind.Network, $"{new Uri(video.DownloadUrl).Host} did not start sending the video within 60 seconds. Try again; if it keeps happening press 'Test connection'.", ex);
        }

        using (response)
        {
            bool append;
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                append = true;
            }
            else if (response.StatusCode == HttpStatusCode.OK)
            {
                append = false; // The server ignored the Range header: start from the beginning.
                existing = 0;
            }
            else if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                DeleteQuietly(partPath);
                throw new LibraryException(LibraryErrorKind.Http, "The partly downloaded file could not be continued. It was cleared; please try again.");
            }
            else
            {
                AppLog.Info($"Video request answered {(int)response.StatusCode} {response.ReasonPhrase} for {video.DownloadUrl}");
                throw new LibraryException(LibraryErrorKind.Http, NetworkErrorText.DescribeStatus(response.StatusCode, new Uri(video.DownloadUrl).Host));
            }

            long total = video.SizeBytes > 0 ? video.SizeBytes : (response.Content.Headers.ContentLength ?? 0) + existing;
            long received = existing;
            var clock = Stopwatch.StartNew();
            long lastReportMs = -1000;
            long speedBase = received;
            long speedBaseMs = 0;
            double speed = 0;

            try
            {
                using Stream input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var output = new FileStream(partPath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, useAsync: true);
                var buffer = new byte[1 << 16];

                while (true)
                {
                    int read;
                    using (var stall = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        stall.CancelAfter(TimeSpan.FromSeconds(StallSeconds));
                        try
                        {
                            read = await input.ReadAsync(buffer.AsMemory(), stall.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            throw new LibraryException(LibraryErrorKind.Network, "The download stalled (no data for a while). Try again; progress so far is kept.");
                        }
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    received += read;

                    long now = clock.ElapsedMilliseconds;
                    if (now - lastReportMs >= 100)
                    {
                        if (now - speedBaseMs >= 500)
                        {
                            speed = (received - speedBase) * 1000.0 / Math.Max(1, now - speedBaseMs);
                            speedBase = received;
                            speedBaseMs = now;
                        }

                        lastReportMs = now;
                        progress?.Report(new DownloadProgress(DownloadPhase.Downloading, received, total, speed));
                    }
                }

                await output.FlushAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or HttpIOException || (ex is IOException && ex.InnerException is System.Net.Sockets.SocketException))
            {
                string host = new Uri(video.DownloadUrl).Host;
                AppLog.Error($"Connection to {host} lost during the download:" + Environment.NewLine + NetworkErrorText.Technical(ex), ex);
                throw new LibraryException(LibraryErrorKind.Network, "The connection was lost during the download. " + NetworkErrorText.Describe(ex, host) + " Progress so far is kept; press Download again to resume.", ex);
            }
            catch (IOException ex) when (ex.InnerException is not OperationCanceledException && !ct.IsCancellationRequested)
            {
                throw WriteFailure(ex);
            }

            progress?.Report(new DownloadProgress(DownloadPhase.Downloading, received, total, speed));
        }
    }

    /// <summary>
    /// What to tell the user when writing the video failed. A full disk is recognised by Windows' error code (ERROR_DISK_FULL or
    /// ERROR_HANDLE_DISK_FULL), never by the words of the message, which are in the language of Windows.
    /// </summary>
    internal static LibraryException WriteFailure(IOException ex)
    {
        bool diskFull = IsDiskFull(ex);
        return new LibraryException(diskFull ? LibraryErrorKind.LowDiskSpace : LibraryErrorKind.Disk,
            diskFull ? "The disk filled up during the download." : "Writing the video to disk failed: " + ex.Message, ex);
    }

    private const int ErrorHandleDiskFull = 39, ErrorDiskFull = 112;

    internal static bool IsDiskFull(IOException ex)
    {
        int hr = ex.HResult;
        // Windows reports Win32 errors as HRESULTs 0x8007xxxx; some paths carry the plain Win32 code.
        int code = (hr & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? hr & 0xFFFF : hr;
        return code is ErrorDiskFull or ErrorHandleDiskFull;
    }

    private static async Task<string> Sha1HexAsync(string path, CancellationToken ct)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        byte[] hash = await SHA1.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error($"Could not delete {path}", ex);
        }
    }
}
