using WinFind.Models;

namespace WinFind.Services;

public enum ResultFilter
{
    All = 0,
    Application = 1,
    File = 2,
    Folder = 3
}

public sealed record SearchResultSet(
    List<SearchItem> Items,
    int AppCount,
    int FileCount,
    int FolderCount);

public sealed class SearchCoordinator : IDisposable
{
    private readonly AppIndexer _appIndexer = new();
    private readonly FileSearchService _fileSearch = new();
    private readonly RecentAppsService _recentApps = new();
    private readonly RunCommandService _runCommandService = new();

    public int IndexedFileCount => _fileSearch.IndexedCount;
    public int IndexedAppCount => _appIndexer.Apps.Count;
    public bool IsIndexing => _fileSearch.IsIndexing;

    public List<SearchItem> GetRecentApps(int maxPinned = 10, int maxRecent = 10)
        => _recentApps.GetRecentApps(_appIndexer.Apps, maxPinned, maxRecent);

    public void RecordAppLaunch(SearchItem item)
        => _recentApps.RecordLaunch(item);

    public void TogglePinRecentApp(SearchItem item)
        => _recentApps.TogglePin(item);

    public void RemoveRecentApp(SearchItem item)
        => _recentApps.RemoveApp(item);

    public event Action? AppsReady;

    public async Task InitializeAsync()
    {
        var appsTask = RefreshAppsAndNotifyAsync();
        var filesTask = _fileSearch.BuildIndexAsync();
        await Task.WhenAll(appsTask, filesTask);
    }

    private async Task RefreshAppsAndNotifyAsync()
    {
        await _appIndexer.RefreshAsync();
        AppsReady?.Invoke();
    }

    public Task RefreshIndexAsync() => InitializeAsync();

    public List<SearchItem> Search(string rawQuery, int maxResults = 50)
        => SearchWithCounts(rawQuery, maxResults, ResultFilter.All).Items;

    public SearchResultSet SearchWithCounts(string rawQuery, int maxResults = 50, ResultFilter filter = ResultFilter.All)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
            return new SearchResultSet([], 0, 0, 0);

        string trimmed = rawQuery.Trim();
        string normQuery = TextNormalizer.Normalize(trimmed);
        if (string.IsNullOrEmpty(normQuery))
            return new SearchResultSet([], 0, 0, 0);

        string[] tokens = normQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool hasWildcard = TextNormalizer.ContainsWildcard(normQuery);
        bool looksLikeExtensionOrPath = hasWildcard || trimmed.Contains('.') || trimmed.Contains('\\') || trimmed.Contains('/');
        int effectiveLimit = hasWildcard ? Math.Max(maxResults, 250) : maxResults;

        var candidates = new List<(SearchItem Item, double Score)>(128);
        int appCount = 0;
        int fileCount = 0;
        int folderCount = 0;

        // 1. Optional inline Spotlight calculation (shown only in All mode)
        if (filter == ResultFilter.All && !trimmed.Contains('?') && !trimmed.StartsWith('*'))
        {
            var calc = CalculatorService.TryEvaluate(trimmed);
            if (calc != null)
            {
                candidates.Add((calc, calc.Score));
            }
        }

        // 1.5 Windows Run (Win+R) commands: .cpl, .msc, PATH/AppPaths executables + arguments, %env%, shell:..., URLs/URIs
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var runHits = _runCommandService.Evaluate(trimmed);
        foreach (var (runItem, runScore) in runHits)
        {
            string dedupKey = string.IsNullOrEmpty(runItem.LaunchArguments)
                ? runItem.FullPath
                : $"{runItem.FullPath}|{runItem.LaunchArguments}";

            if (!seenPaths.Add(dedupKey))
                continue;

            if (runItem.Category == SearchCategory.Folder)
            {
                folderCount++;
                if (filter is ResultFilter.All or ResultFilter.Folder)
                    candidates.Add((runItem, runScore));
            }
            else
            {
                appCount++;
                if (filter is ResultFilter.All or ResultFilter.Application)
                    candidates.Add((runItem, runScore));
            }
        }

        // 2. Direct path browsing (e.g. C:\..., C:\Projects\*.sln, ~\Downloads\*.pdf)
        var pathHits = _fileSearch.SearchDirectPath(trimmed);
        foreach (var hit in pathHits)
        {
            if (seenPaths.Add(hit.FullPath))
            {
                if (hit.Category == SearchCategory.Folder)
                {
                    folderCount++;
                    if (filter is ResultFilter.All or ResultFilter.Folder)
                        candidates.Add((hit, hit.Score));
                }
                else
                {
                    fileCount++;
                    if (filter is ResultFilter.All or ResultFilter.File)
                        candidates.Add((hit, hit.Score));
                }
            }
        }

        // 3. Search Applications & System Commands
        bool isExtensionOnlyWildcard = hasWildcard && normQuery.Contains('.') && !normQuery.EndsWith(".exe", StringComparison.Ordinal);
        if (!isExtensionOnlyWildcard)
        {
            foreach (var app in _appIndexer.Apps)
            {
                double score = TextNormalizer.ScoreMatch(trimmed, normQuery, tokens, app.Title, app.NormalizedTitle, app.NormalizedSubtitle);
                if (score > 0)
                {
                    appCount++;
                    if (filter is ResultFilter.All or ResultFilter.Application)
                    {
                        if (!looksLikeExtensionOrPath)
                        {
                            score += app.Category == SearchCategory.Application ? 65 : 45;
                        }
                        candidates.Add((app, score));
                    }
                }
            }
        }

        // 4. Search Indexed Files & Folders
        DateTime now = DateTime.Now;
        DateTime recentCutoff = now.AddDays(-14);
        foreach (var item in _fileSearch.Values)
        {
            if (item.FullPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                !normQuery.EndsWith(".lnk", StringComparison.Ordinal))
                continue;

            if (seenPaths.Count > 0 && seenPaths.Contains(item.FullPath))
                continue;

            double score = TextNormalizer.ScoreMatch(trimmed, normQuery, tokens, item.Title, item.NormalizedTitle, item.NormalizedSubtitle);
            if (score > 0)
            {
                bool isFolder = item.Category == SearchCategory.Folder;
                if (isFolder)
                    folderCount++;
                else
                    fileCount++;

                bool matchesFilter = filter == ResultFilter.All ||
                                     (filter == ResultFilter.Folder && isFolder) ||
                                     (filter == ResultFilter.File && !isFolder);

                if (!matchesFilter)
                    continue;

                if (isFolder && !isExtensionOnlyWildcard)
                    score += 18;

                if (item.LastModified.HasValue)
                {
                    if (hasWildcard)
                    {
                        double ageDays = Math.Max(0, (now - item.LastModified.Value).TotalDays);
                        score += Math.Max(0, 35 - Math.Log10(ageDays + 1) * 14);
                    }
                    else if (item.LastModified.Value >= recentCutoff)
                    {
                        score += 12;
                    }
                }

                candidates.Add((item, score));
            }
        }

        var sorted = candidates
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => hasWildcard ? (x.Item.LastModified ?? DateTime.MinValue) : DateTime.MinValue)
            .ThenBy(x => x.Item.Title.Length)
            .Take(effectiveLimit)
            .Select(x => x.Item)
            .ToList();

        return new SearchResultSet(sorted, appCount, fileCount, folderCount);
    }

    public void Dispose()
    {
        _fileSearch.Dispose();
    }
}
