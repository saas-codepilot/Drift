using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MacAerialScreenSaver.Library;

internal enum ItemState
{
    NotDownloaded,
    Queued,
    Preparing,
    Downloading,
    Verifying,
    Ready,
    Failed,
}

/// <summary>
/// Everything one library card shows. It has no window code in it, so it can be tested without a display.
/// Properties raise PropertyChanged so the card updates while a download runs.
/// </summary>
internal sealed class LibraryItemViewModel : INotifyPropertyChanged
{
    private ItemState _state = ItemState.NotDownloaded;
    private ResolvedVideo? _info;
    private StoredVideo? _stored;
    private double _fraction;
    private string _progressText = "";
    private string _errorText = "";
    private long _partialBytes;
    private bool _isSelected;
    private bool _isFavorite;
    private bool _marked;
    private bool _unavailable;

    public LibraryItemViewModel(CatalogItem item, SourceInfo? source)
    {
        Item = item;
        Source = source;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>CI's measurement of this clip (camera speed, cuts, codec), or null if it has not been assessed.</summary>
    public ClipQuality? Quality { get; set; }

    public string CurationStatus => Quality?.Status ?? "Not assessed";

    public bool IsRejected => Quality?.Status == ClipQuality.Rejected;

    /// <summary>Shown on the card only when the clip is not a plain "Approved".</summary>
    public string CurationBadge => Quality?.Status switch
    {
        ClipQuality.Review => "Under review",
        ClipQuality.Rejected => "Not recommended",
        _ => "",
    };

    public bool HasCurationBadge => CurationBadge.Length > 0;

    public string CurationReason => Quality?.Reason ?? "";

    /// <summary>"VP9 - 30 fps", measured from the real file.</summary>
    public string CodecText => Quality is { Codec.Length: > 0 } q ? $"{q.Codec.ToUpperInvariant()}{(q.Fps is > 0 and < 241 ? $" - {q.Fps:0.#} fps" : "")}" : "";

    public bool HasCodecText => CodecText.Length > 0;

    public CatalogItem Item { get; }

    public SourceInfo? Source { get; }

    public string Id => Item.Id;

    public string Title => Item.Title;

    public string Category => CategoryMap.Display(Item.Category);

    public string Description => Item.Description;

    public string SourceText => Source is null ? "Unknown source" : Source.Name;

    public ItemState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
            {
                Changed(nameof(StatusText), nameof(IsBusy), nameof(CanDownload), nameof(CanCancel), nameof(CanDelete),
                    nameof(CanSelect), nameof(ShowProgress), nameof(IsIndeterminate), nameof(ShowError),
                    nameof(CanPreview), nameof(IsReady), nameof(CanMark), nameof(DownloadButtonText), nameof(PreviewNote));
            }
        }
    }

    /// <summary>The newest information from the source (or the saved copy of it).</summary>
    public ResolvedVideo? Info
    {
        get => _info;
        set
        {
            _info = value;
            Unavailable = false;
            ChangedDetails();
        }
    }

    /// <summary>What was saved with the downloaded file. Used when the source cannot be reached.</summary>
    public StoredVideo? Stored
    {
        get => _stored;
        set
        {
            _stored = value;
            ChangedDetails();
        }
    }

    /// <summary>The source says this video no longer exists.</summary>
    public bool Unavailable
    {
        get => _unavailable;
        set
        {
            if (Set(ref _unavailable, value))
            {
                Changed(nameof(StatusText), nameof(CanDownload));
            }
        }
    }

    public long PartialBytes
    {
        get => _partialBytes;
        set
        {
            if (Set(ref _partialBytes, value))
            {
                Changed(nameof(StatusText), nameof(DownloadButtonText));
            }
        }
    }

    public double Fraction
    {
        get => _fraction;
        set => Set(ref _fraction, value);
    }

    public string ProgressText
    {
        get => _progressText;
        set => Set(ref _progressText, value);
    }

    public string ErrorText
    {
        get => _errorText;
        set
        {
            if (Set(ref _errorText, value))
            {
                Changed(nameof(ShowError));
            }
        }
    }

    /// <summary>"Use in screen saver" tick box. Only meaningful for downloaded videos.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>The star on the card.</summary>
    public bool IsFavorite
    {
        get => _isFavorite;
        set => Set(ref _isFavorite, value);
    }

    /// <summary>The "download this" tick box on the card. Separate from <see cref="IsSelected"/> ("play this in the screen saver").</summary>
    public bool MarkedForDownload
    {
        get => _marked;
        set => Set(ref _marked, value);
    }

    // ---- what is known about the video ----

    public int PixelWidth => Width;

    public int PixelHeight => Height;

    public double DurationSeconds => Duration;

    public long SizeBytes => Size;

    /// <summary>"4K", "1080p", "720p", "Low resolution" or empty. Judged from the real pixel size, never from the title.</summary>
    public bool HasQualityBadge => QualityBadge.Length > 0;

    public string QualityBadge => ResolvedVideo.QualityOf(Width, Height);

    public string LicenseShort => !string.IsNullOrWhiteSpace(_stored?.LicenseName) ? _stored!.LicenseName : _info?.LicenseName ?? "";

    /// <summary>
    /// True only when the source has told us (live or from the saved snapshot) a real https file address and an allowed licence.
    /// Nothing is ever downloaded without this.
    /// </summary>
    public bool HasVerifiedSource => _info is not null && _info.LicenseAllowed
        && _info.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The source offers a small stream, so the video can be watched without downloading the original.</summary>
    public bool HasPreviewStream => _info is { HasPreview: true };

    public string PreviewUrl => _info?.PreviewUrl ?? "";

    /// <summary>The Preview button is shown only when something real can be played: the downloaded file, or a stream the source provides.</summary>
    public bool CanPreview => _state == ItemState.Ready || HasPreviewStream;

    public bool IsReady => _state == ItemState.Ready;

    /// <summary>Can this card be ticked for a bulk download?</summary>
    public bool CanMark => CanDownload && HasVerifiedSource;

    private int Width => _stored?.Width > 0 ? _stored.Width : _info?.Width ?? 0;

    private int Height => _stored?.Height > 0 ? _stored.Height : _info?.Height ?? 0;

    private double Duration => _stored?.DurationSeconds > 0 ? _stored.DurationSeconds : _info?.DurationSeconds ?? 0;

    private long Size => _stored?.SizeBytes > 0 ? _stored.SizeBytes : _info?.SizeBytes ?? 0;

    public string ResolutionText
    {
        get
        {
            if (Width <= 0 || Height <= 0)
            {
                return "";
            }

            string label = ResolvedVideo.QualityOf(Width, Height);
            return label.Length > 0 ? $"{label} ({Width}x{Height})" : $"{Width}x{Height}";
        }
    }

    /// <summary>Warning about low-resolution or portrait source files; empty when the file is fine.</summary>
    public string QualityNote => ResolvedVideo.QualityNoteOf(Width, Height);

    public bool HasQualityNote => QualityNote.Length > 0;

    public string DurationText => FormatDuration(Duration);

    public string SizeText => Size > 0 ? VideoSupport.FormatFileSize(Size) : "";

    public string LicenseText
    {
        get
        {
            string license = !string.IsNullOrWhiteSpace(_stored?.LicenseName) ? _stored!.LicenseName : _info?.LicenseName ?? "";
            string author = !string.IsNullOrWhiteSpace(_stored?.Author) ? _stored!.Author : _info?.Author ?? "";
            if (license.Length == 0 && author.Length == 0)
            {
                return "";
            }

            return author.Length == 0 ? license : license.Length == 0 ? author : $"{license} - {author}";
        }
    }

    /// <summary>"4K (3840x2160) - 3:16 - 245.1 MB", skipping whatever is not known yet.</summary>
    public string DetailsText => string.Join("  -  ", new[] { ResolutionText, DurationText, SizeText }.Where(t => t.Length > 0));

    public string SourceLine => LicenseText.Length > 0 ? $"Source: {SourceText}  -  {LicenseText}" : $"Source: {SourceText}";

    public bool HasPageUrl => PageUrl.Length > 0;

    public string PageUrl => !string.IsNullOrWhiteSpace(_stored?.PageUrl) ? _stored!.PageUrl : _info?.PageUrl ?? "";

    /// <summary>The one-line state shown on the card.</summary>
    public string StatusText => _state switch
    {
        ItemState.Ready => "Downloaded - available offline",
        ItemState.Queued => "Waiting for the current download to finish",
        ItemState.Preparing => "Checking the source...",
        ItemState.Downloading => "Downloading",
        ItemState.Verifying => "Checking the file...",
        ItemState.Failed => "Download failed",
        _ when _unavailable => "No longer available at the source",
        _ when _partialBytes > 0 => $"Paused - {VideoSupport.FormatFileSize(_partialBytes)} already downloaded",
        _ when _info is null && _stored is null => "Not downloaded (size not checked yet)",
        _ => "Not downloaded",
    };

    public bool IsBusy => _state is ItemState.Queued or ItemState.Preparing or ItemState.Downloading or ItemState.Verifying;

    public bool CanDownload => !IsBusy && _state != ItemState.Ready && !_unavailable;

    public bool CanCancel => IsBusy;

    public bool CanDelete => _state == ItemState.Ready || (!IsBusy && _partialBytes > 0);

    public bool CanSelect => _state == ItemState.Ready;

    public bool ShowProgress => _state is ItemState.Preparing or ItemState.Downloading or ItemState.Verifying;

    public bool IsIndeterminate => _state is ItemState.Preparing or ItemState.Verifying || _fraction < 0;

    public bool ShowError => _errorText.Length > 0 && _state != ItemState.Ready;

    public string DownloadButtonText => _state == ItemState.Failed ? "Retry" : _partialBytes > 0 ? "Resume" : "Download";

    /// <summary>What the Preview button will really play. Never promises a preview the source does not offer.</summary>
    public string PreviewNote => _state == ItemState.Ready
        ? "Plays the downloaded file from your PC"
        : HasPreviewStream
            ? $"Streams a small {_info!.PreviewHeight}p copy from the source ({(_info.PreviewSizeBytes > 0 ? VideoSupport.FormatFileSize(_info.PreviewSizeBytes) : "size unknown")}); the original is not downloaded"
            : "The source offers no preview stream; use the source page to watch it";

    public string DeleteButtonText => _state == ItemState.Ready ? "Delete" : "Discard partial";

    // ---- updates from the downloader ----

    public void ApplyProgress(DownloadProgress p)
    {
        State = p.Phase switch
        {
            DownloadPhase.Preparing => ItemState.Preparing,
            DownloadPhase.Verifying => ItemState.Verifying,
            _ => ItemState.Downloading,
        };

        Fraction = p.Fraction;
        string total = p.TotalBytes > 0 ? VideoSupport.FormatFileSize(p.TotalBytes) : "unknown size";
        string speed = p.BytesPerSecond > 1 ? $" - {VideoSupport.FormatFileSize((long)p.BytesPerSecond)}/s" : "";
        ProgressText = p.Phase switch
        {
            DownloadPhase.Preparing => "Asking the source for the file...",
            DownloadPhase.Verifying => "Verifying the download...",
            _ => $"{VideoSupport.FormatFileSize(p.BytesReceived)} of {total}{speed}",
        };
        Changed(nameof(IsIndeterminate));
    }

    public static string FormatDuration(double seconds)
    {
        if (seconds <= 0)
        {
            return "";
        }

        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private void ChangedDetails() =>
        Changed(nameof(ResolutionText), nameof(QualityNote), nameof(HasQualityNote), nameof(DurationText), nameof(SizeText), nameof(LicenseText), nameof(DetailsText), nameof(PageUrl), nameof(HasPageUrl), nameof(SourceLine), nameof(StatusText),
            nameof(PixelWidth), nameof(PixelHeight), nameof(DurationSeconds), nameof(SizeBytes), nameof(QualityBadge), nameof(HasQualityBadge), nameof(LicenseShort),
            nameof(HasVerifiedSource), nameof(HasPreviewStream), nameof(PreviewUrl), nameof(CanPreview), nameof(CanMark), nameof(PreviewNote));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Changed(name!);
        return true;
    }

    private void Changed(params string[] names)
    {
        foreach (string n in names)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        }
    }
}
