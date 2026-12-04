using System.IO;
using Microsoft.Win32;
using WinFind.Models;

namespace WinFind.Services;

public sealed class RunCommandService
{
    private readonly Dictionary<string, string> _appPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RunCatalogEntry> _catalog = new();
    private readonly string[] _searchDirs;
    private readonly string[] _pathExtensions = [".exe", ".cpl", ".msc", ".bat", ".cmd", ".com"];

    private sealed record RunCatalogEntry(
        string Command,
        string NormalizedCommand,
        string Description,
        string NormalizedDescription,
        string TargetPath,
        string? Arguments,
        bool IsShellCommand,
        bool IsFolder);

    public RunCommandService()
    {
        _searchDirs = BuildSearchDirectories();
        LoadRegistryAppPaths();
        BuildWellKnownCatalog();
    }

    private static string[] BuildSearchDirectories()
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddDir(string? d)
        {
            if (string.IsNullOrWhiteSpace(d)) return;
            string clean = d.Trim().Trim('"');
            if (clean.Length > 0 && Directory.Exists(clean) && seen.Add(clean))
            {
                dirs.Add(clean);
            }
        }

        AddDir(Environment.SystemDirectory);
        AddDir(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        AddDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Wbem"));

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string part in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                AddDir(Environment.ExpandEnvironmentVariables(part));
            }
        }

        return dirs.ToArray();
    }

    private void LoadRegistryAppPaths()
    {
        ReadAppPathsHive(Registry.CurrentUser);
        ReadAppPathsHive(Registry.LocalMachine);
    }

    private void ReadAppPathsHive(RegistryKey root)
    {
        try
        {
            using var appPathsKey = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths");
            if (appPathsKey == null) return;

            foreach (string subName in appPathsKey.GetSubKeyNames())
            {
                try
                {
                    using var sub = appPathsKey.OpenSubKey(subName);
                    if (sub?.GetValue(null) is not string rawTarget || string.IsNullOrWhiteSpace(rawTarget))
                        continue;

                    string target = Environment.ExpandEnvironmentVariables(rawTarget.Trim().Trim('"'));
                    if (!File.Exists(target)) continue;

                    _appPaths.TryAdd(subName, target);
                    string withoutExt = Path.GetFileNameWithoutExtension(subName);
                    if (!string.IsNullOrEmpty(withoutExt))
                    {
                        _appPaths.TryAdd(withoutExt, target);
                    }
                }
                catch
                {
                    // Ignore inaccessible entry
                }
            }
        }
        catch
        {
            // Ignore
        }
    }

    private void BuildWellKnownCatalog()
    {
        string sys32 = Environment.SystemDirectory;
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        (string Cmd, string Desc, string PathOrUri, string? Args, bool IsShell, bool IsDir)[] entries =
        [
            // Control Panel (.cpl)
            ("ncpa.cpl", "Ağ Bağlantıları (Denetim Masası)", Path.Combine(sys32, "ncpa.cpl"), null, false, false),
            ("appwiz.cpl", "Programlar ve Özellikler (Program Ekle/Kaldır)", Path.Combine(sys32, "appwiz.cpl"), null, false, false),
            ("sysdm.cpl", "Sistem Özellikleri ve Ortam Değişkenleri", Path.Combine(sys32, "sysdm.cpl"), null, false, false),
            ("mmsys.cpl", "Ses Ayarları ve Kayıt Aygıtları", Path.Combine(sys32, "mmsys.cpl"), null, false, false),
            ("inetcpl.cpl", "İnternet Özellikleri", Path.Combine(sys32, "inetcpl.cpl"), null, false, false),
            ("powercfg.cpl", "Güç Seçenekleri", Path.Combine(sys32, "powercfg.cpl"), null, false, false),
            ("timedate.cpl", "Tarih ve Saat Ayarları", Path.Combine(sys32, "timedate.cpl"), null, false, false),
            ("firewall.cpl", "Windows Defender Güvenlik Duvarı", Path.Combine(sys32, "firewall.cpl"), null, false, false),
            ("desk.cpl", "Görüntü Ayarları", Path.Combine(sys32, "desk.cpl"), null, false, false),
            ("main.cpl", "Fare Özellikleri", Path.Combine(sys32, "main.cpl"), null, false, false),
            ("intl.cpl", "Bölge ve Dil Seçenekleri", Path.Combine(sys32, "intl.cpl"), null, false, false),
            ("joy.cpl", "Oyun Kumandaları", Path.Combine(sys32, "joy.cpl"), null, false, false),

            // MMC Snap-ins (.msc)
            ("services.msc", "Hizmetler (Windows Services)", Path.Combine(sys32, "services.msc"), null, false, false),
            ("devmgmt.msc", "Aygıt Yöneticisi", Path.Combine(sys32, "devmgmt.msc"), null, false, false),
            ("diskmgmt.msc", "Disk Yönetimi", Path.Combine(sys32, "diskmgmt.msc"), null, false, false),
            ("compmgmt.msc", "Bilgisayar Yönetimi", Path.Combine(sys32, "compmgmt.msc"), null, false, false),
            ("eventvwr.msc", "Olay Görüntüleyicisi (Event Viewer)", Path.Combine(sys32, "eventvwr.msc"), null, false, false),
            ("taskschd.msc", "Görev Zamanlayıcı (Task Scheduler)", Path.Combine(sys32, "taskschd.msc"), null, false, false),
            ("gpedit.msc", "Yerel Grup İlkesi Düzenleyicisi", Path.Combine(sys32, "gpedit.msc"), null, false, false),
            ("secpol.msc", "Yerel Güvenlik İlkesi", Path.Combine(sys32, "secpol.msc"), null, false, false),
            ("lusrmgr.msc", "Yerel Kullanıcılar ve Gruplar", Path.Combine(sys32, "lusrmgr.msc"), null, false, false),
            ("certmgr.msc", "Kullanıcı Sertifikaları Yönetimi", Path.Combine(sys32, "certmgr.msc"), null, false, false),
            ("certlm.msc", "Bilgisayar Sertifikaları Yönetimi", Path.Combine(sys32, "certlm.msc"), null, false, false),
            ("wf.msc", "Gelişmiş Güvenlik Özellikli Güvenlik Duvarı", Path.Combine(sys32, "wf.msc"), null, false, false),
            ("perfmon.msc", "Performans İzleyicisi", Path.Combine(sys32, "perfmon.msc"), null, false, false),

            // Classic Win+R Executables
            ("regedit", "Kayıt Defteri Düzenleyicisi", Path.Combine(winDir, "regedit.exe"), null, false, false),
            ("msconfig", "Sistem Yapılandırması (MSConfig)", Path.Combine(sys32, "msconfig.exe"), null, false, false),
            ("winver", "Windows Sürümü Hakkında", Path.Combine(sys32, "winver.exe"), null, false, false),
            ("dxdiag", "DirectX Tanı Aracı", Path.Combine(sys32, "dxdiag.exe"), null, false, false),
            ("mstsc", "Uzak Masaüstü Bağlantısı (RDP)", Path.Combine(sys32, "mstsc.exe"), null, false, false),
            ("resmon", "Kaynak İzleyicisi (Resource Monitor)", Path.Combine(sys32, "resmon.exe"), null, false, false),
            ("cleanmgr", "Disk Temizleme", Path.Combine(sys32, "cleanmgr.exe"), null, false, false),
            ("charmap", "Karakter Eşlem", Path.Combine(sys32, "charmap.exe"), null, false, false),
            ("osk", "Ekran Klavyesi", Path.Combine(sys32, "osk.exe"), null, false, false),
            ("control", "Denetim Masası", Path.Combine(sys32, "control.exe"), null, false, false),
            ("taskmgr", "Görev Yöneticisi", Path.Combine(sys32, "Taskmgr.exe"), null, false, false),
            ("cmd", "Komut İstemi (Command Prompt)", Path.Combine(sys32, "cmd.exe"), null, false, false),
            ("powershell", "Windows PowerShell", Path.Combine(sys32, @"WindowsPowerShell\v1.0\powershell.exe"), null, false, false),
            ("calc", "Hesap Makinesi", Path.Combine(sys32, "calc.exe"), null, false, false),
            ("notepad", "Not Defteri", Path.Combine(sys32, "notepad.exe"), null, false, false),
            ("mspaint", "Paint", Path.Combine(sys32, "mspaint.exe"), null, false, false),
            ("msinfo32", "Sistem Bilgisi", Path.Combine(sys32, "msinfo32.exe"), null, false, false),
            ("snippingtool", "Ekran Alıntısı Aracı", Path.Combine(sys32, "SnippingTool.exe"), null, false, false),

            // Environment & Shell Folders (Classic Win+R folder shortcuts)
            ("%temp%", "Kullanıcı Geçici Dosyalar Klasörü (Temp)", Path.GetTempPath().TrimEnd('\\'), null, false, true),
            ("temp", "Windows Temp Klasörü", Path.Combine(winDir, "Temp"), null, false, true),
            ("prefetch", "Windows Prefetch Klasörü", Path.Combine(winDir, "Prefetch"), null, false, true),
            ("%appdata%", "AppData Roaming Klasörü", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), null, false, true),
            ("%localappdata%", "AppData Local Klasörü", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), null, false, true),
            ("%programdata%", "ProgramData Klasörü", Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), null, false, true),
            ("%userprofile%", "Kullanıcı Profil Klasörü", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), null, false, true),
            ("shell:startup", "Başlangıç Klasörü (Kullanıcı)", "shell:startup", null, true, true),
            ("shell:common startup", "Başlangıç Klasörü (Tüm Kullanıcılar)", "shell:common startup", null, true, true),
            ("shell:sendto", "Gönder (SendTo) Klasörü", "shell:sendto", null, true, true),
            ("shell:recent", "Son Kullanılan Öğeler Klasörü", "shell:recent", null, true, true),
            ("shell:AppsFolder", "Yüklü Tüm Windows Uygulamaları Klasörü", "shell:AppsFolder", null, true, true),

            // Windows Settings URIs
            ("ms-settings:", "Windows Ayarları", "ms-settings:", null, false, false),
            ("ms-settings:windowsupdate", "Windows Update Ayarları", "ms-settings:windowsupdate", null, false, false),
            ("ms-settings:appsfeatures", "Yüklü Uygulamalar Ayarları", "ms-settings:appsfeatures", null, false, false),
            ("ms-settings:display", "Ekran Ayarları", "ms-settings:display", null, false, false),
            ("ms-settings:network", "Ağ ve İnternet Ayarları", "ms-settings:network", null, false, false),
        ];

        foreach (var e in entries)
        {
            if (!e.IsShell && !e.PathOrUri.StartsWith("ms-", StringComparison.OrdinalIgnoreCase))
            {
                if (e.IsDir && !Directory.Exists(e.PathOrUri)) continue;
                if (!e.IsDir && !File.Exists(e.PathOrUri)) continue;
            }

            _catalog.Add(new RunCatalogEntry(
                e.Cmd,
                TextNormalizer.Normalize(e.Cmd),
                e.Desc,
                TextNormalizer.Normalize(e.Desc),
                e.PathOrUri,
                e.Args,
                e.IsShell,
                e.IsDir));
        }
    }

    public List<(SearchItem Item, double Score)> Evaluate(string rawInput)
    {
        var results = new List<(SearchItem Item, double Score)>();
        if (string.IsNullOrWhiteSpace(rawInput))
            return results;

        bool forcedPrefix = rawInput.TrimStart().StartsWith('>');
        string query = forcedPrefix ? rawInput.TrimStart()[1..].Trim() : rawInput.Trim();
        if (string.IsNullOrEmpty(query))
            return results;

        // Ignore wildcard file searches like "*.sln" unless forced with '>'
        if (!forcedPrefix && TextNormalizer.ContainsWildcard(query))
            return results;

        var addedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Try exact Win+R command / path / URI / executable+arguments resolution
        var directHit = TryResolveDirectCommand(query, forcedPrefix);
        if (directHit != null)
        {
            addedKeys.Add(directHit.Value.Item.FullPath + "|" + directHit.Value.Item.LaunchArguments);
            results.Add(directHit.Value);
        }

        // 2. Match well-known Win+R catalog commands by prefix (e.g. "ncpa", "appwiz", "%tem", "shell:st", "services")
        string normQuery = TextNormalizer.Normalize(query);
        foreach (var entry in _catalog)
        {
            string key = entry.TargetPath + "|" + entry.Arguments;
            if (addedKeys.Contains(key)) continue;

            double score = 0;
            if (entry.NormalizedCommand.Equals(normQuery, StringComparison.Ordinal))
            {
                score = 1150;
            }
            else if (entry.NormalizedCommand.StartsWith(normQuery, StringComparison.Ordinal) && normQuery.Length >= 2)
            {
                score = 960 - (entry.NormalizedCommand.Length - normQuery.Length) * 2;
            }

            if (score > 0)
            {
                addedKeys.Add(key);
                results.Add((CreateCatalogItem(entry), score));
            }
        }

        return results;
    }

    private (SearchItem Item, double Score)? TryResolveDirectCommand(string query, bool forcedPrefix)
    {
        string expanded = Environment.ExpandEnvironmentVariables(query);

        // A. Special 'shell:' folder command (e.g. shell:startup, shell:downloads, shell:cache)
        if (expanded.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && expanded.Length > 6)
        {
            return (new SearchItem
            {
                Title = expanded,
                NormalizedTitle = TextNormalizer.Normalize(expanded),
                Subtitle = "Windows Kabuk Klasörünü Aç (Win+R)",
                NormalizedSubtitle = "windows kabuk klasorunu ac",
                FullPath = expanded,
                Category = SearchCategory.RunCommand,
                IsShellApp = true,
                IconSourcePath = Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            }, 1180);
        }

        // B. Environment variable / UNC / direct folder path (e.g. %temp%, %appdata%, \\server\share)
        if ((query.Contains('%') || expanded.StartsWith(@"\\", StringComparison.Ordinal)) &&
            (Directory.Exists(expanded) || IsUncRoot(expanded)))
        {
            return (new SearchItem
            {
                Title = query.Contains('%') ? $"{query}  →  {expanded}" : expanded,
                NormalizedTitle = TextNormalizer.Normalize(query),
                Subtitle = "Klasörü / Ağ Konumunu Aç (Win+R)",
                NormalizedSubtitle = "klasoru ac",
                FullPath = expanded,
                Category = SearchCategory.Folder,
                IconSourcePath = Directory.Exists(expanded) ? expanded : Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            }, 1180);
        }

        // C. URI protocols & Web URLs (ms-settings:..., http://..., https://..., www....)
        if (IsUriOrWebCommand(expanded, out string normalizedUri, out string uriDesc))
        {
            return (new SearchItem
            {
                Title = query,
                NormalizedTitle = TextNormalizer.Normalize(query),
                Subtitle = uriDesc,
                NormalizedSubtitle = TextNormalizer.Normalize(uriDesc),
                FullPath = normalizedUri,
                Category = SearchCategory.RunCommand,
                IconSourcePath = normalizedUri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)
                    ? @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel"
                    : null
            }, 1160);
        }

        // D. Split executable + arguments (e.g. "mstsc /v:192.168.1.10", "cmd /k ipconfig", "notepad C:\test.txt", "chrome --incognito")
        var (cmdPart, argsPart) = SplitCommandAndArguments(expanded);
        if (string.IsNullOrWhiteSpace(cmdPart))
            return null;

        bool hasArgs = !string.IsNullOrWhiteSpace(argsPart);
        string? resolvedExe = ResolveExecutablePath(cmdPart);

        if (resolvedExe != null)
        {
            // Look up friendly description if this matches a known catalog command
            string normCmd = TextNormalizer.Normalize(cmdPart);
            string normCmdNoExt = TextNormalizer.Normalize(Path.GetFileNameWithoutExtension(cmdPart));
            var catalogMatch = _catalog.FirstOrDefault(c =>
                c.NormalizedCommand.Equals(normCmd, StringComparison.Ordinal) ||
                c.NormalizedCommand.Equals(normCmdNoExt, StringComparison.Ordinal));

            string displayTitle = hasArgs
                ? $"{Path.GetFileName(resolvedExe)} {argsPart}"
                : (catalogMatch != null ? $"{catalogMatch.Command} — {catalogMatch.Description}" : Path.GetFileName(resolvedExe));

            string subtitle = hasArgs
                ? $"Çalıştır (Win+R): \"{resolvedExe}\" {argsPart}"
                : $"Çalıştır (Win+R): {resolvedExe}";

            // Boost score to top if exact Win+R command, has arguments, has .cpl/.msc/.exe extension, or '>' prefix
            bool explicitExtension = cmdPart.Contains('.');
            double score = (forcedPrefix || hasArgs || explicitExtension || catalogMatch != null) ? 1170 : 1040;

            return (new SearchItem
            {
                Title = displayTitle,
                NormalizedTitle = TextNormalizer.Normalize(displayTitle),
                Subtitle = subtitle,
                NormalizedSubtitle = TextNormalizer.Normalize(subtitle),
                FullPath = resolvedExe,
                LaunchArguments = argsPart,
                Category = SearchCategory.RunCommand,
                IconSourcePath = resolvedExe
            }, score);
        }

        // E. If user explicitly prefixed with '>', allow raw ShellExecute via cmd / Windows Run even for shell builtins
        if (forcedPrefix)
        {
            string cmdExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            return (new SearchItem
            {
                Title = $"Çalıştır: {query}",
                NormalizedTitle = TextNormalizer.Normalize(query),
                Subtitle = "Komut İsteminde Çalıştır (cmd /k)",
                NormalizedSubtitle = "komut isteminde calistir",
                FullPath = cmdExe,
                LaunchArguments = $"/k {query}",
                Category = SearchCategory.RunCommand,
                IconSourcePath = cmdExe
            }, 1150);
        }

        return null;
    }

    private string? ResolveExecutablePath(string cmdToken)
    {
        // 1. Direct file path
        if ((cmdToken.Contains('\\') || cmdToken.Contains('/')) && File.Exists(cmdToken))
            return Path.GetFullPath(cmdToken);

        // 2. Registry App Paths (e.g. chrome, winword, excel, msedge, code, devenv)
        if (_appPaths.TryGetValue(cmdToken, out var appPath) && File.Exists(appPath))
            return appPath;

        bool hasExt = Path.HasExtension(cmdToken);

        // 3. System32, Windows, and PATH directories
        foreach (string dir in _searchDirs)
        {
            if (hasExt)
            {
                string candidate = Path.Combine(dir, cmdToken);
                if (File.Exists(candidate)) return candidate;
            }
            else
            {
                foreach (string ext in _pathExtensions)
                {
                    string candidate = Path.Combine(dir, cmdToken + ext);
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }

        return null;
    }

    private static SearchItem CreateCatalogItem(RunCatalogEntry entry)
    {
        return new SearchItem
        {
            Title = $"{entry.Command} — {entry.Description}",
            NormalizedTitle = entry.NormalizedCommand,
            Subtitle = entry.IsShellCommand ? $"Çalıştır (Win+R): {entry.Command}" : $"Çalıştır (Win+R): {entry.TargetPath}",
            NormalizedSubtitle = entry.NormalizedDescription,
            FullPath = entry.TargetPath,
            LaunchArguments = entry.Arguments,
            IsShellApp = entry.IsShellCommand,
            Category = entry.IsFolder && !entry.IsShellCommand ? SearchCategory.Folder : SearchCategory.RunCommand,
            IconSourcePath = entry.IsShellCommand
                ? Environment.GetFolderPath(Environment.SpecialFolder.Windows)
                : entry.TargetPath
        };
    }

    private static (string Command, string? Arguments) SplitCommandAndArguments(string input)
    {
        string trimmed = input.Trim();
        if (trimmed.Length == 0) return (string.Empty, null);

        // If the entire string is an existing file path with spaces (unquoted), keep it whole
        if (File.Exists(trimmed))
            return (trimmed, null);

        if (trimmed[0] == '"')
        {
            int closing = trimmed.IndexOf('"', 1);
            if (closing > 1)
            {
                string cmd = trimmed[1..closing];
                string rest = trimmed[(closing + 1)..].Trim();
                return (cmd, rest.Length > 0 ? rest : null);
            }
        }

        int spaceIdx = trimmed.IndexOf(' ');
        if (spaceIdx < 0)
            return (trimmed, null);

        return (trimmed[..spaceIdx], trimmed[(spaceIdx + 1)..].Trim());
    }

    private static bool IsUncRoot(string path)
        => path.StartsWith(@"\\", StringComparison.Ordinal) && path.Length >= 3 && !path.Contains(' ');

    private static bool IsUriOrWebCommand(string input, out string normalizedUri, out string description)
    {
        normalizedUri = input;
        description = string.Empty;
        if (input.Contains(' ')) return false;

        if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            description = "Varsayılan Tarayıcıda Aç (Win+R)";
            return true;
        }

        if (input.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && input.Length > 5 && input.Contains('.'))
        {
            normalizedUri = "https://" + input;
            description = $"Varsayılan Tarayıcıda Aç: {normalizedUri}";
            return true;
        }

        if (input.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("ms-windows-store:", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            description = "Windows URI Komutunu Çalıştır (Win+R)";
            return true;
        }

        return false;
    }
}
