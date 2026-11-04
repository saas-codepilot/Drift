using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace MacAerialScreenSaver.Library;

internal enum LocalFileStatus { Ready, Missing, Unsupported }

/// <summary>
/// One of the user's own video files on the My Library tab. Only the path is stored; the file is never copied or uploaded.
/// It has no window code, so it can be tested without a display.
/// </summary>
internal sealed class LocalVideoItem : INotifyPropertyChanged
{
    private bool _isFavorite;
    private LocalFileStatus _status;
    private string _statusText = "";
    private string _sizeText = "";

    public LocalVideoItem(string path, bool isFavorite = false)
    {
        Path = path;
        _isFavorite = isFavorite;
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; }

    public string FileName => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";

    public LocalFileStatus Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    /// <summary>"Ready", or the reason the file cannot play (for example "The file was not found...").</summary>
    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public string SizeText
    {
        get => _sizeText;
        private set => Set(ref _sizeText, value);
    }

    public bool IsProblem => Status != LocalFileStatus.Ready;

    public bool IsFavorite
    {
        get => _isFavorite;
        set => Set(ref _isFavorite, value);
    }

    /// <summary>Checks the file again (it may have been moved or deleted since the list was loaded).</summary>
    public void Refresh()
    {
        string? problem = MediaFormats.Problem(Path);
        bool exists = File.Exists(Path);
        Status = problem is null ? LocalFileStatus.Ready : exists ? LocalFileStatus.Unsupported : LocalFileStatus.Missing;
        StatusText = problem ?? "Ready";
        SizeText = exists ? FormatSize(SafeLength(Path)) : "";
        OnChanged(nameof(IsProblem));
    }

    public static string FormatSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "";
        }

        const double Mb = 1024.0 * 1024.0;
        return bytes >= 1024L * 1024 * 1024 ? $"{bytes / (Mb * 1024.0):0.0} GB" : $"{Math.Max(0.1, bytes / Mb):0.#} MB";
    }

    private static long SafeLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            OnChanged(name);
        }
    }

    private void OnChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
