using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using WinFind.Interop;

namespace WinFind.Models;

public enum SearchCategory
{
    Calculation,
    RunCommand,
    Application,
    Folder,
    File,
    SystemCommand
}

public sealed class SearchItem : INotifyPropertyChanged
{
    private ImageSource? _icon;
    private bool _iconLoaded;
    private bool _isPinned;

    public required string Title { get; init; }
    public required string NormalizedTitle { get; init; }
    public required string Subtitle { get; init; }
    public required string NormalizedSubtitle { get; init; }
    public required string FullPath { get; init; }
    public required SearchCategory Category { get; init; }
    public string? LaunchArguments { get; init; }
    public string? IconSourcePath { get; init; }
    public string? FallbackShellPath { get; set; }
    public bool IsShellApp { get; init; }
    public long? FileSizeBytes { get; init; }
    public DateTime? LastModified { get; init; }

    public double Score { get; set; }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned != value)
            {
                _isPinned = value;
                OnPropertyChanged();
            }
        }
    }

    public bool HasIcon => _icon != null;

    public string FallbackGlyph => Category switch
    {
        SearchCategory.RunCommand => "\uE756",                                  // Command Prompt / Run Icon
        SearchCategory.Application or SearchCategory.SystemCommand => "\uECAA", // App Icon
        SearchCategory.Folder => "\uE8B7",                                      // Folder Icon
        SearchCategory.Calculation => "\uE94E",                                 // Calculator / Equal
        _ => "\uE7C3"                                                           // File
    };

    public string CategoryLabel => Category switch
    {
        SearchCategory.Calculation => "HESAPLAMA",
        SearchCategory.RunCommand => "ÇALIŞTIR",
        SearchCategory.Application => "UYGULAMA",
        SearchCategory.SystemCommand => "SİSTEM",
        SearchCategory.Folder => "KLASÖR",
        SearchCategory.File => GetFriendlyFileType(),
        _ => "ÖĞE"
    };

    public string ActionHint => Category switch
    {
        SearchCategory.Calculation => "↵ Kopyala",
        SearchCategory.RunCommand => "↵ Çalıştır",
        SearchCategory.Application or SearchCategory.SystemCommand => "↵ Çalıştır",
        SearchCategory.Folder => "↵ Klasörü Aç",
        _ => "↵ Aç"
    };

    public ImageSource? Icon
    {
        get
        {
            if (!_iconLoaded)
            {
                _iconLoaded = true;
                LoadIconAsync();
            }
            return _icon;
        }
        set
        {
            _icon = value;
            _iconLoaded = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasIcon));
        }
    }

    private void LoadIconAsync()
    {
        string iconTarget = IconSourcePath ?? FullPath;
        if (Category == SearchCategory.Calculation || string.IsNullOrWhiteSpace(iconTarget))
            return;

        if (iconTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            iconTarget.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            iconTarget = ".html";
        }

        bool isDir = Category == SearchCategory.Folder || Directory.Exists(iconTarget);
        bool isApp = Category is SearchCategory.Application or SearchCategory.SystemCommand or SearchCategory.RunCommand;

        IconHelper.EnqueueIconLoad(iconTarget, isDir, isApp && iconTarget != ".html", FallbackShellPath, img =>
        {
            if (img != null)
            {
                _icon = img;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    OnPropertyChanged(nameof(Icon));
                    OnPropertyChanged(nameof(HasIcon));
                }, System.Windows.Threading.DispatcherPriority.Background);
            }
        });
    }

    public ImageSource? GetPreviewImage()
    {
        if (Category == SearchCategory.File && IsImageFile())
        {
            return IconHelper.GetIconSync(FullPath, isDirectory: false, isApp: false, size: 256, allowThumbnail: true) ?? Icon;
        }
        return Icon;
    }

    public bool IsImageFile()
    {
        string ext = Path.GetExtension(FullPath).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".ico";
    }

    public string FormattedSize
    {
        get
        {
            if (FileSizeBytes is null) return Category == SearchCategory.Folder ? "Klasör" : "Uygulama";
            double bytes = FileSizeBytes.Value;
            string[] units = ["B", "KB", "MB", "GB", "TB"];
            int order = 0;
            while (bytes >= 1024 && order < units.Length - 1)
            {
                order++;
                bytes /= 1024;
            }
            return $"{bytes:0.#} {units[order]}";
        }
    }

    public string FormattedModified => LastModified?.ToString("dd.MM.yyyy HH:mm") ?? "-";

    private string GetFriendlyFileType()
    {
        string ext = Path.GetExtension(FullPath).TrimStart('.').ToUpperInvariant();
        return string.IsNullOrEmpty(ext) ? "DOSYA" : $"{ext} DOSYASI";
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
