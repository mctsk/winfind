using System.IO;
using System.Runtime.InteropServices;
using WinFind.Models;

namespace WinFind.Services;

public sealed class AppIndexer
{
    private volatile IReadOnlyList<SearchItem> _apps = Array.Empty<SearchItem>();

    public IReadOnlyList<SearchItem> Apps => _apps;

    private static readonly string[] IgnoredShortcutWords =
    [
        "uninstall", "kaldır", "kaldir", "readme", "benioku", "help", "yardım", "yardim",
        "release notes", "license", "lisans", "documentation"
    ];

    public Task RefreshAsync()
    {
        return Task.Run(() =>
        {
            var seenNames = new Dictionary<string, SearchItem>(StringComparer.OrdinalIgnoreCase);

            // 1. Scan Start Menu & Desktop shortcuts (.lnk, .appref-ms, .url)
            var shortcutRoots = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            };

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string oneDriveDesktop = Path.Combine(userProfile, "OneDrive", "Masaüstü");
            string oneDriveDesktopEn = Path.Combine(userProfile, "OneDrive", "Desktop");
            if (Directory.Exists(oneDriveDesktop)) shortcutRoots.Add(oneDriveDesktop);
            if (Directory.Exists(oneDriveDesktopEn)) shortcutRoots.Add(oneDriveDesktopEn);

            foreach (string root in shortcutRoots.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                bool isDesktop = root.Contains("Desktop", StringComparison.OrdinalIgnoreCase)
                              || root.Contains("Masaüstü", StringComparison.OrdinalIgnoreCase);

                ScanShortcutDirectory(root, recurse: !isDesktop, seenNames);
            }

            // 2. Scan Windows AppsFolder (Store/UWP/MSIX & registered Win32 apps) via Shell COM on STA thread
            ScanShellAppsFolder(seenNames);

            // 3. Built-in quick Windows System Utilities
            AddSystemCommands(seenNames);

            _apps = seenNames.Values
                .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        });
    }

    private static void ScanShortcutDirectory(string directory, bool recurse, Dictionary<string, SearchItem> seen)
    {
        try
        {
            var option = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = recurse,
                MaxRecursionDepth = 6
            };

            foreach (string file in Directory.EnumerateFiles(directory, "*.*", option))
            {
                string ext = Path.GetExtension(file);
                if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".appref-ms", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".url", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string title = Path.GetFileNameWithoutExtension(file).Trim();
                if (string.IsNullOrWhiteSpace(title)) continue;

                string normTitle = TextNormalizer.Normalize(title);
                if (IgnoredShortcutWords.Any(w => normTitle.Contains(w, StringComparison.Ordinal)))
                    continue;

                if (seen.ContainsKey(normTitle)) continue;

                var info = new FileInfo(file);
                string subtitle = "Uygulama";
                seen[normTitle] = new SearchItem
                {
                    Title = title,
                    NormalizedTitle = normTitle,
                    Subtitle = subtitle,
                    NormalizedSubtitle = TextNormalizer.Normalize(subtitle),
                    FullPath = file,
                    Category = SearchCategory.Application,
                    LastModified = info.Exists ? info.LastWriteTime : null
                };
            }
        }
        catch
        {
            // Ignore inaccessible folders
        }
    }

    private static void ScanShellAppsFolder(Dictionary<string, SearchItem> seen)
    {
        var staThread = new Thread(() =>
        {
            object? shellObj = null;
            object? folderObj = null;
            object? itemsObj = null;
            try
            {
                Type? shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType == null) return;

                shellObj = Activator.CreateInstance(shellType);
                if (shellObj == null) return;

                dynamic shell = shellObj;
                folderObj = shell.NameSpace("shell:AppsFolder");
                if (folderObj == null) return;

                dynamic folder = folderObj;
                itemsObj = folder.Items();
                if (itemsObj == null) return;

                dynamic items = itemsObj;
                foreach (dynamic item in items)
                {
                    try
                    {
                        string? name = item.Name as string;
                        string? appId = item.Path as string;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId))
                            continue;

                        string normTitle = TextNormalizer.Normalize(name);
                        if (IgnoredShortcutWords.Any(w => normTitle.Contains(w, StringComparison.Ordinal)))
                            continue;

                        string fullShellPath = $"shell:AppsFolder\\{appId}";
                        if (seen.TryGetValue(normTitle, out var existingItem))
                        {
                            // Attach shell:AppsFolder path as icon fallback in case the .lnk/.url has a missing/broken icon
                            existingItem.FallbackShellPath ??= fullShellPath;
                            continue;
                        }

                        seen[normTitle] = new SearchItem
                        {
                            Title = name.Trim(),
                            NormalizedTitle = normTitle,
                            Subtitle = "Windows Uygulaması",
                            NormalizedSubtitle = "windows uygulamasi",
                            FullPath = fullShellPath,
                            Category = SearchCategory.Application,
                            IsShellApp = true
                        };
                    }
                    catch
                    {
                        // Continue next item
                    }
                }
            }
            catch
            {
                // Ignore COM errors
            }
            finally
            {
                if (itemsObj != null && Marshal.IsComObject(itemsObj)) Marshal.ReleaseComObject(itemsObj);
                if (folderObj != null && Marshal.IsComObject(folderObj)) Marshal.ReleaseComObject(folderObj);
                if (shellObj != null && Marshal.IsComObject(shellObj)) Marshal.ReleaseComObject(shellObj);
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.IsBackground = true;
        staThread.Start();
        staThread.Join(TimeSpan.FromSeconds(4));
    }

    private static void AddSystemCommands(Dictionary<string, SearchItem> seen)
    {
        (string Title, string Subtitle, string FileName, string? Args, bool IsShell)[] commands =
        [
            ("Ayarlar (Windows Settings)", "Sistem Ayarları", @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", null, true),
            ("Denetim Masası", "Sistem ve Güvenlik", Path.Combine(Environment.SystemDirectory, "control.exe"), null, false),
            ("Görev Yöneticisi", "Performans ve İşlemler", Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"), null, false),
            ("Aygıt Yöneticisi", "Donanım ve Sürücüler", Path.Combine(Environment.SystemDirectory, "devmgmt.msc"), null, false),
            ("Disk Yönetimi", "Depolama ve Bölümler", Path.Combine(Environment.SystemDirectory, "diskmgmt.msc"), null, false),
            ("Hizmetler (Services)", "Arka Plan Hizmetleri", Path.Combine(Environment.SystemDirectory, "services.msc"), null, false),
            ("Kayıt Defteri Düzenleyicisi (Regedit)", "Sistem Kayıt Defteri", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe"), null, false),
        ];

        foreach (var cmd in commands)
        {
            string norm = TextNormalizer.Normalize(cmd.Title);
            if (!seen.ContainsKey(norm))
            {
                seen[norm] = new SearchItem
                {
                    Title = cmd.Title,
                    NormalizedTitle = norm,
                    Subtitle = cmd.Subtitle,
                    NormalizedSubtitle = TextNormalizer.Normalize(cmd.Subtitle),
                    FullPath = cmd.FileName,
                    LaunchArguments = cmd.Args,
                    IsShellApp = cmd.IsShell,
                    Category = SearchCategory.SystemCommand
                };
            }
        }
    }
}
