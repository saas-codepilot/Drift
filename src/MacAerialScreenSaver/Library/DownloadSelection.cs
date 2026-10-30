namespace MacAerialScreenSaver.Library;

/// <summary>What pressing "Download selected" would do, worked out before anything starts.</summary>
internal sealed record SelectionSummary(
    IReadOnlyList<LibraryItemViewModel> ToDownload,
    long TotalBytes,
    long RemainingBytes,
    int UnknownSizeCount,
    IReadOnlyList<string> Skipped)
{
    public int Count => ToDownload.Count;
}

internal static class DownloadSelection
{
    /// <summary>
    /// Ticked cards that can really be downloaded now are listed in ToDownload. Ticked cards that cannot (already downloaded,
    /// already running, no longer at the source, or without a verified licence and file address) are named in Skipped with the reason.
    /// TotalBytes is the size of the files; RemainingBytes subtracts partial files that will be resumed.
    /// </summary>
    public static SelectionSummary Summarize(IEnumerable<LibraryItemViewModel> items)
    {
        var go = new List<LibraryItemViewModel>();
        var skipped = new List<string>();
        foreach (LibraryItemViewModel item in items.Where(i => i.MarkedForDownload))
        {
            if (item.State == ItemState.Ready)
            {
                skipped.Add($"{item.Title}: already downloaded");
            }
            else if (item.IsBusy)
            {
                skipped.Add($"{item.Title}: already downloading");
            }
            else if (item.Unavailable)
            {
                skipped.Add($"{item.Title}: no longer available at the source");
            }
            else if (!item.HasVerifiedSource)
            {
                skipped.Add($"{item.Title}: licence or file address not verified yet");
            }
            else if (go.Any(g => string.Equals(g.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
            {
                skipped.Add($"{item.Title}: listed twice");
            }
            else
            {
                go.Add(item);
            }
        }

        long total = go.Sum(i => Math.Max(0, i.SizeBytes));
        long remaining = go.Sum(i => Math.Max(0, i.SizeBytes - Math.Min(i.PartialBytes, Math.Max(0, i.SizeBytes))));
        return new SelectionSummary(go, total, remaining, go.Count(i => i.SizeBytes <= 0), skipped);
    }

    /// <summary>The text of the confirmation box. Nothing starts until the person confirms it.</summary>
    public static string ConfirmText(SelectionSummary s)
    {
        var lines = new List<string>
        {
            s.Count == 1 ? "Download 1 video?" : $"Download {s.Count} videos?",
            "",
            $"Total size: {VideoSupport.FormatFileSize(s.TotalBytes)}" + (s.RemainingBytes < s.TotalBytes ? $" ({VideoSupport.FormatFileSize(s.RemainingBytes)} still to fetch, the rest is already on disk)" : ""),
        };
        if (s.UnknownSizeCount > 0)
        {
            lines.Add($"{s.UnknownSizeCount} video(s) have no size reported yet, so the total may be higher.");
        }

        lines.Add("Videos are downloaded one after another. You can cancel any download and resume it later.");
        if (s.Skipped.Count > 0)
        {
            lines.Add("");
            lines.Add("These ticked videos will not be downloaded:");
            lines.AddRange(s.Skipped.Take(8).Select(t => " - " + t));
            if (s.Skipped.Count > 8)
            {
                lines.Add($" - and {s.Skipped.Count - 8} more");
            }
        }

        return string.Join(Environment.NewLine, lines);
    }
}
