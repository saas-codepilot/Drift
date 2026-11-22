using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using MacAerialScreenSaver.Library;

namespace MacAerialScreenSaver.Favourites;

/// <summary>
/// Downloads one free copy next to a details file that says what it is, who made it and under which licence (CC BY and CC BY-SA require that credit).
/// The licence is checked again here, so nothing without an allowed licence is ever written.
/// </summary>
internal sealed class FavouriteDownloader
{
    private readonly HttpClient _http;

    public FavouriteDownloader(HttpClient http) => _http = http;

    public async Task<string> DownloadAsync(FavouriteEntry entry, FreeCopy copy, string folder, CancellationToken ct)
    {
        if (!LicensePolicy.IsAllowed(copy.Info.LicenseName)) throw new InvalidOperationException("The licence of this file does not allow copying it.");
        if (!copy.Info.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The download address is not a secure (https) address.");
        Directory.CreateDirectory(folder);
        string baseName = SafeName(entry.DisplayName);
        string target = Path.Combine(folder, baseName + "." + copy.Format);
        for (int n = 2; File.Exists(target); n++) target = Path.Combine(folder, $"{baseName} ({n}).{copy.Format}");
        string part = target + ".part";

        try
        {
            using HttpResponseMessage response = await _http.GetAsync(copy.Info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (Stream src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await src.CopyToAsync(dst, ct).ConfigureAwait(false);
            }

            var length = new FileInfo(part).Length;
            if (copy.Info.SizeBytes > 0 && length != copy.Info.SizeBytes) throw new IOException($"The file arrived incomplete ({length} of {copy.Info.SizeBytes} bytes).");
            if (copy.Info.Sha1.Length > 0)
            {
                string sha1;
                await using (var read = File.OpenRead(part)) sha1 = Convert.ToHexString(await SHA1.HashDataAsync(read, ct).ConfigureAwait(false));
                if (!sha1.Equals(copy.Info.Sha1, StringComparison.OrdinalIgnoreCase)) throw new IOException("The downloaded file does not match the checksum the source reported.");
            }

            File.Move(part, target, overwrite: false);
        }
        catch
        {
            try { File.Delete(part); } catch (IOException) { /* nothing more to do */ }
            throw;
        }

        File.WriteAllText(Path.ChangeExtension(target, ".details.json"), JsonSerializer.Serialize(Details(entry, copy, target), new JsonSerializerOptions { WriteIndented = true }));
        return target;
    }

    internal static object Details(FavouriteEntry e, FreeCopy c, string file) => new
    {
        title = e.Title,
        artist = e.Artist,
        album = e.Album,
        playedIn = e.Source,
        savedAt = e.SavedUtc,
        file = Path.GetFileName(file),
        format = c.Format,
        sourceName = c.SourceName,
        sourcePage = c.Info.PageUrl,
        author = c.Info.Author,
        license = c.Info.LicenseName,
        licenseUrl = c.Info.LicenseUrl,
        attribution = $"\"{e.Title}\" by {(c.Info.Author.Length > 0 ? c.Info.Author : "the credited author")}, {c.Info.LicenseName}, {c.SourceName}: {c.Info.PageUrl}",
    };

    internal static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        string s = new string(name.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
        if (s.Length > 120) s = s[..120].TrimEnd();
        return s.Length == 0 ? "Favourite" : s;
    }
}
