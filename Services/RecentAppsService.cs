using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using WinFind.Models;

namespace WinFind.Services;

public sealed class RecentAppsService
{
    private readonly Dictionary<string, DateTime> _manualLaunches = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _storagePath;

    private static readonly HashSet<string> IgnoredSystemApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "ping", "cmd", "conhost", "powershell", "pwsh", "winfind", "explorer",
        "xbox game bar", "game bar", "windows security", "get started", "ipconfig"
    };

    public RecentAppsService()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinFind");
        Directory.CreateDirectory(dir);
        _storagePath = Path.Combine(dir, "recent_apps.json");
        LoadManualHistory();
    }

    public void RecordLaunch(SearchItem item)
    {
        if (item.Category is not (SearchCategory.Application or SearchCategory.SystemCommand))
            return;

        lock (_manualLaunches)
        {
            _manualLaunches[item.NormalizedTitle] = DateTime.UtcNow;
            SaveManualHistory();
        }
    }

    public List<SearchItem> GetRecentApps(IReadOnlyList<SearchItem> indexedApps, int count = 10)
    {
        if (indexedApps.Count == 0)
            return [];

        // 1. Read Windows Explorer UserAssist launch timestamps (real OS-wide app launch history)
        var userAssistTimes = ReadUserAssistTimestamps();

        // 2. Also inspect currently open windowed desktop processes for active session recency
        var runningProcessTimes = ReadRunningWindowedProcessTimes();

        var scored = new List<(SearchItem App, DateTime LastUsed)>();

        lock (_manualLaunches)
        {
            foreach (var app in indexedApps)
            {
                if (app.Category != SearchCategory.Application)
                    continue;

                if (IgnoredSystemApps.Contains(app.NormalizedTitle))
                    continue;

                // Skip plain http/https documentation links
                if (app.FullPath.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && IsWebDocUrl(app.FullPath))
                    continue;

                DateTime bestTime = DateTime.MinValue;

                // Source A: Launched via WinFind
                if (_manualLaunches.TryGetValue(app.NormalizedTitle, out var manualUtc))
                {
                    if (manualUtc > bestTime) bestTime = manualUtc;
                }

                // Source B: Windows UserAssist (match by AppUserModelId, .lnk filename, or FallbackShellPath)
                DateTime uaTime = MatchUserAssist(app, userAssistTimes);
                if (uaTime > bestTime) bestTime = uaTime;

                // Source C: Currently running foreground/desktop application window
                if (runningProcessTimes.TryGetValue(app.NormalizedTitle, out var procUtc))
                {
                    if (procUtc > bestTime) bestTime = procUtc;
                }

                if (bestTime > DateTime.MinValue)
                {
                    scored.Add((app, bestTime));
                }
            }
        }

        var result = scored
            .OrderByDescending(x => x.LastUsed)
            .Select(x => x.App)
            .Take(count)
            .ToList();

        // If fewer than 10 found in history on a brand-new profile, pad with common installed apps
        if (result.Count < count)
        {
            var existing = new HashSet<string>(result.Select(r => r.NormalizedTitle), StringComparer.OrdinalIgnoreCase);
            foreach (var app in indexedApps)
            {
                if (app.Category == SearchCategory.Application &&
                    !IgnoredSystemApps.Contains(app.NormalizedTitle) &&
                    existing.Add(app.NormalizedTitle))
                {
                    result.Add(app);
                    if (result.Count >= count) break;
                }
            }
        }

        return result;
    }

    private static DateTime MatchUserAssist(SearchItem app, Dictionary<string, DateTime> uaMap)
    {
        DateTime best = DateTime.MinValue;

        void CheckKey(string? key)
        {
            if (!string.IsNullOrWhiteSpace(key) && uaMap.TryGetValue(key, out var dt) && dt > best)
            {
                best = dt;
            }
        }

        if (app.IsShellApp && app.FullPath.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
        {
            string appId = app.FullPath[@"shell:AppsFolder\".Length..];
            CheckKey(appId);
        }

        if (!string.IsNullOrWhiteSpace(app.FallbackShellPath) &&
            app.FallbackShellPath.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
        {
            string appId = app.FallbackShellPath[@"shell:AppsFolder\".Length..];
            CheckKey(appId);
        }

        if (!app.IsShellApp)
        {
            CheckKey(Path.GetFileName(app.FullPath));
            CheckKey(Path.GetFileNameWithoutExtension(app.FullPath));
        }

        CheckKey(app.Title);
        return best;
    }

    private static Dictionary<string, DateTime> ReadUserAssistTimestamps()
    {
        var map = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var uaRoot = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist");
            if (uaRoot == null) return map;

            foreach (string guidKeyName in uaRoot.GetSubKeyNames())
            {
                using var countKey = uaRoot.OpenSubKey($@"{guidKeyName}\Count");
                if (countKey == null) continue;

                foreach (string rawValueName in countKey.GetValueNames())
                {
                    if (countKey.GetValue(rawValueName) is not byte[] bytes || bytes.Length < 68)
                        continue;

                    long fileTime = BitConverter.ToInt64(bytes, 60);
                    if (fileTime <= 0) continue;

                    DateTime utc;
                    try
                    {
                        utc = DateTime.FromFileTimeUtc(fileTime);
                        if (utc.Year < 2020 || utc > DateTime.UtcNow.AddDays(1))
                            continue;
                    }
                    catch
                    {
                        continue;
                    }

                    string decoded = DecodeRot13(rawValueName);
                    RegisterKey(map, decoded, utc);

                    // Also register leaf filename (e.g. "{GUID}\Google Chrome.lnk" -> "Google Chrome.lnk" & "Google Chrome")
                    int lastSlash = decoded.LastIndexOf('\\');
                    if (lastSlash >= 0 && lastSlash < decoded.Length - 1)
                    {
                        string fileName = decoded[(lastSlash + 1)..];
                        RegisterKey(map, fileName, utc);
                        if (fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                            fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            RegisterKey(map, Path.GetFileNameWithoutExtension(fileName), utc);
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore registry errors
        }

        return map;
    }

    private static Dictionary<string, DateTime> ReadRunningWindowedProcessTimes()
    {
        var map = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                        continue;

                    string normName = TextNormalizer.Normalize(proc.ProcessName);
                    DateTime startUtc = proc.StartTime.ToUniversalTime();
                    RegisterKey(map, normName, startUtc);
                }
                catch
                {
                    // Ignore protected system processes
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore
        }
        return map;
    }

    private static bool IsWebDocUrl(string urlFilePath)
    {
        try
        {
            foreach (string line in File.ReadLines(urlFilePath))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                {
                    string u = line[4..].Trim();
                    return u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                           u.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        catch
        {
            // Ignore
        }
        return false;
    }

    private static void RegisterKey(Dictionary<string, DateTime> map, string key, DateTime utc)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        if (!map.TryGetValue(key, out var existing) || utc > existing)
        {
            map[key] = utc;
        }
    }

    private static string DecodeRot13(string input)
    {
        return string.Create(input.Length, input, static (span, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                if (c is >= 'A' and <= 'Z')
                    span[i] = (char)((c - 'A' + 13) % 26 + 'A');
                else if (c is >= 'a' and <= 'z')
                    span[i] = (char)((c - 'a' + 13) % 26 + 'a');
                else
                    span[i] = c;
            }
        });
    }

    private void LoadManualHistory()
    {
        try
        {
            if (!File.Exists(_storagePath)) return;
            string json = File.ReadAllText(_storagePath);
            var dict = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(json);
            if (dict == null) return;

            foreach (var kvp in dict)
            {
                _manualLaunches[kvp.Key] = kvp.Value;
            }
        }
        catch
        {
            // Ignore corrupt cache
        }
    }

    private void SaveManualHistory()
    {
        try
        {
            string json = JsonSerializer.Serialize(_manualLaunches);
            File.WriteAllText(_storagePath, json);
        }
        catch
        {
            // Ignore
        }
    }
}
