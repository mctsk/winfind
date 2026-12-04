using System.Collections.Concurrent;
using System.IO;
using WinFind.Models;

namespace WinFind.Services;

public sealed class FileSearchService : IDisposable
{
    private readonly ConcurrentDictionary<string, SearchItem> _indexedItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = new();
    private volatile bool _isIndexing;
    private bool _disposed;

    public int IndexedCount => _indexedItems.Count;
    public bool IsIndexing => _isIndexing;

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppData", "node_modules", ".git", ".svn", ".hg", ".vs", ".vscode", ".idea",
        "bin", "obj", "__pycache__", ".venv", "venv", ".nuget", ".cargo", ".rustup",
        ".gemini", ".cache", ".next", ".nuxt", "dist", "build", "out", "target",
        "packages", ".dotnet", ".gradle", ".m2", "coverage", "$Recycle.Bin",
        "System Volume Information", "Windows", "Program Files", "Program Files (x86)",
        "ProgramData", "Recovery", "PerfLogs"
    };

    public Task BuildIndexAsync()
    {
        if (_isIndexing) return Task.CompletedTask;

        return Task.Run(() =>
        {
            _isIndexing = true;
            try
            {
                var roots = GetUserSearchRoots();
                SetupWatchers(roots);

                foreach (var (path, maxDepth) in roots)
                {
                    IndexDirectoryRecursive(path, 0, maxDepth);
                }
            }
            finally
            {
                _isIndexing = false;
            }
        });
    }

    private static List<(string Path, int MaxDepth)> GetUserSearchRoots()
    {
        var list = new List<(string Path, int MaxDepth)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRoot(string? folder, int depth)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
            string full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
            // Avoid adding subdirectories of already added roots with deeper/equal depth
            if (seen.Add(full))
            {
                list.Add((full, depth));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // Priority user & developer folders (OneDrive + Local + Source Repos)
        AddRoot(Path.Combine(userProfile, "OneDrive"), 8);
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), 7);
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), 7);
        AddRoot(Path.Combine(userProfile, "Downloads"), 6);
        AddRoot(Path.Combine(userProfile, "source"), 9);
        AddRoot(Path.Combine(userProfile, "Projects"), 8);
        AddRoot(Path.Combine(userProfile, "AndroidStudioProjects"), 8);
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), 5);
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), 5);
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), 5);

        // Top-level items inside C:\Users\<user> (including Work OneDrive folders like "OneDrive - ...")
        if (Directory.Exists(userProfile))
        {
            try
            {
                foreach (string subDir in Directory.EnumerateDirectories(userProfile))
                {
                    string dirName = Path.GetFileName(subDir);
                    if (dirName.StartsWith('.') || SkippedDirectories.Contains(dirName))
                        continue;

                    int depth = dirName.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase) ? 8 : 6;
                    AddRoot(subDir, depth);
                }
            }
            catch
            {
                // Ignore
            }
        }

        // Also check custom developer/work folders on system drive root (e.g. C:\Projects, C:\inetpub, etc.)
        string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        if (Directory.Exists(sysRoot))
        {
            HashSet<string> sysRootSkip = new(StringComparer.OrdinalIgnoreCase)
            {
                "Users", "Windows", "Program Files", "Program Files (x86)", "ProgramData",
                "PerfLogs", "Recovery", "$Recycle.Bin", "System Volume Information",
                "DRIVERS", "AMD", "Intel", "NVIDIA", "MSOCache", "$WinREAgent"
            };
            try
            {
                foreach (string rootDir in Directory.EnumerateDirectories(sysRoot))
                {
                    string name = Path.GetFileName(rootDir);
                    if (name.StartsWith('$') || name.StartsWith('.') || sysRootSkip.Contains(name))
                        continue;
                    AddRoot(rootDir, 5);
                }
            }
            catch
            {
                // Ignore
            }
        }

        // Secondary fixed drives (e.g., D:\, E:\) up to moderate depth
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady && drive.DriveType == DriveType.Fixed)
                {
                    string root = drive.RootDirectory.FullName;
                    string sysDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                    if (!root.Equals(sysDrive, StringComparison.OrdinalIgnoreCase))
                    {
                        AddRoot(root, 7);
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }

        return list;
    }

    private void IndexDirectoryRecursive(string dirPath, int depth, int maxDepth)
    {
        if (depth > maxDepth || _indexedItems.Count > 200_000)
            return;

        try
        {
            if (depth > 0)
            {
                TryAddEntry(dirPath, isDirectory: true);
            }

            foreach (string file in Directory.EnumerateFiles(dirPath))
            {
                string fileName = Path.GetFileName(file);
                if (string.IsNullOrEmpty(fileName) || fileName.StartsWith('.') || fileName.StartsWith("~$"))
                    continue;

                string ext = Path.GetExtension(fileName);
                // Skip Start Menu / Desktop app shortcuts already shown in AppIndexer? Keep non-app files, or skip .tmp/.ini
                if (ext.Equals(".ini", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".tmp", StringComparison.OrdinalIgnoreCase))
                    continue;

                TryAddEntry(file, isDirectory: false);
            }

            if (depth < maxDepth)
            {
                foreach (string subDir in Directory.EnumerateDirectories(dirPath))
                {
                    string dirName = Path.GetFileName(subDir);
                    if (string.IsNullOrEmpty(dirName) || dirName.StartsWith('.') || SkippedDirectories.Contains(dirName))
                        continue;

                    var attr = File.GetAttributes(subDir);
                    if ((attr & FileAttributes.Hidden) != 0 || (attr & FileAttributes.System) != 0)
                        continue;

                    IndexDirectoryRecursive(subDir, depth + 1, maxDepth);
                }
            }
        }
        catch
        {
            // Ignore inaccessible directories
        }
    }

    private void TryAddEntry(string fullPath, bool isDirectory)
    {
        try
        {
            string name = Path.GetFileName(fullPath);
            if (string.IsNullOrWhiteSpace(name)) return;

            string parentDir = Path.GetDirectoryName(fullPath) ?? fullPath;
            string displayPath = ShortenUserPath(parentDir);

            long? size = null;
            DateTime? modified = null;

            if (isDirectory)
            {
                var di = new DirectoryInfo(fullPath);
                if (di.Exists) modified = di.LastWriteTime;
            }
            else
            {
                var fi = new FileInfo(fullPath);
                if (fi.Exists)
                {
                    size = fi.Length;
                    modified = fi.LastWriteTime;
                }
            }

            _indexedItems[fullPath] = new SearchItem
            {
                Title = name,
                NormalizedTitle = TextNormalizer.Normalize(name),
                Subtitle = displayPath,
                NormalizedSubtitle = TextNormalizer.Normalize(displayPath),
                FullPath = fullPath,
                Category = isDirectory ? SearchCategory.Folder : SearchCategory.File,
                FileSizeBytes = size,
                LastModified = modified
            };
        }
        catch
        {
            // Ignore
        }
    }

    private void SetupWatchers(List<(string Path, int MaxDepth)> roots)
    {
        ClearWatchers();

        foreach (var (path, _) in roots.Take(8))
        {
            try
            {
                if (!Directory.Exists(path)) continue;

                var watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                };

                watcher.Created += (s, e) => OnFsChanged(e.FullPath);
                watcher.Changed += (s, e) => OnFsChanged(e.FullPath);
                watcher.Deleted += (s, e) => _indexedItems.TryRemove(e.FullPath, out _);
                watcher.Renamed += (s, e) =>
                {
                    _indexedItems.TryRemove(e.OldFullPath, out _);
                    OnFsChanged(e.FullPath);
                };

                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch
            {
                // Ignore watcher limit or permission errors
            }
        }
    }

    private void OnFsChanged(string fullPath)
    {
        if (ShouldSkipPath(fullPath)) return;

        if (Directory.Exists(fullPath))
            TryAddEntry(fullPath, isDirectory: true);
        else if (File.Exists(fullPath))
            TryAddEntry(fullPath, isDirectory: false);
    }

    private static bool ShouldSkipPath(string fullPath)
    {
        string[] parts = fullPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (string part in parts)
        {
            if (part.StartsWith('.') || part.StartsWith("~$") || SkippedDirectories.Contains(part))
                return true;
        }
        return false;
    }

    public IEnumerable<SearchItem> Values => _indexedItems.Values;

    public List<SearchItem> SearchDirectPath(string rawQuery)
    {
        var results = new List<SearchItem>();
        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(rawQuery.Trim());
            if (expanded.StartsWith('~'))
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                expanded = Path.Combine(home, expanded[1..].TrimStart('\\', '/'));
            }

            if (!expanded.Contains(":\\", StringComparison.Ordinal) && !expanded.StartsWith("\\\\", StringComparison.Ordinal))
                return results;

            string? dir = Directory.Exists(expanded) ? expanded : Path.GetDirectoryName(expanded);
            string filter = Directory.Exists(expanded) ? string.Empty : Path.GetFileName(expanded);

            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return results;

            string normFilter = TextNormalizer.Normalize(filter);
            bool filterHasWildcard = TextNormalizer.ContainsWildcard(normFilter);

            if (!filterHasWildcard && Directory.Exists(expanded))
            {
                results.Add(new SearchItem
                {
                    Title = Path.GetFileName(expanded.TrimEnd('\\')) is { Length: > 0 } n ? n : expanded,
                    NormalizedTitle = TextNormalizer.Normalize(expanded),
                    Subtitle = expanded,
                    NormalizedSubtitle = TextNormalizer.Normalize(expanded),
                    FullPath = expanded,
                    Category = SearchCategory.Folder,
                    Score = 1100
                });
            }

            foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
            {
                string name = Path.GetFileName(entry);
                string normName = TextNormalizer.Normalize(name);
                if (!string.IsNullOrEmpty(normFilter))
                {
                    bool matched = filterHasWildcard
                        ? TextNormalizer.MatchesWildcard(normName, normFilter)
                        : normName.Contains(normFilter, StringComparison.Ordinal);

                    if (!matched) continue;
                }

                bool isDir = Directory.Exists(entry);
                results.Add(new SearchItem
                {
                    Title = name,
                    NormalizedTitle = normName,
                    Subtitle = ShortenUserPath(dir),
                    NormalizedSubtitle = TextNormalizer.Normalize(dir),
                    FullPath = entry,
                    Category = isDir ? SearchCategory.Folder : SearchCategory.File,
                    Score = isDir ? 950 : 920
                });

                if (results.Count >= 100) break;
            }
        }
        catch
        {
            // Ignore invalid paths
        }

        return results;
    }

    private static string ShortenUserPath(string path)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) && path.StartsWith(home, StringComparison.OrdinalIgnoreCase))
        {
            string rel = path[home.Length..].TrimStart(Path.DirectorySeparatorChar);
            return string.IsNullOrEmpty(rel) ? "~" : $"~\\{rel}";
        }
        return path;
    }

    private void ClearWatchers()
    {
        foreach (var w in _watchers)
        {
            try { w.Dispose(); } catch { }
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearWatchers();
    }
}
