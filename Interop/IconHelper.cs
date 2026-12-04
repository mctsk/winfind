using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinFind.Interop;

public static class IconHelper
{
    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<Action> StaWorkQueue = new();
    private static int? _blankFileIconIndex;

    static IconHelper()
    {
        var staThread = new Thread(() =>
        {
            foreach (var action in StaWorkQueue.GetConsumingEnumerable())
            {
                try
                {
                    action();
                }
                catch
                {
                    // Keep worker alive
                }
            }
        })
        {
            IsBackground = true,
            Name = "WinFind-STA-IconWorker"
        };
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
        public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; }
    }

    [Flags]
    private enum SIIGBF
    {
        SIIGBF_RESIZETOFIT = 0x00,
        SIIGBF_BIGGERSIZEOK = 0x01,
        SIIGBF_MEMORYONLY = 0x02,
        SIIGBF_ICONONLY = 0x04,
        SIIGBF_THUMBNAILONLY = 0x08,
        SIIGBF_INCACHEONLY = 0x10,
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage([In, MarshalAs(UnmanagedType.Struct)] SIZE size, [In] SIIGBF flags, out IntPtr phbm);
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        [PreserveSig] int Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        [PreserveSig] int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        [PreserveSig] int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        [PreserveSig] int GetIDList(out IntPtr ppidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        [PreserveSig] int GetHotkey(out short pwHotkey);
        [PreserveSig] int SetHotkey(short wHotkey);
        [PreserveSig] int GetShowCmd(out int piShowCmd);
        [PreserveSig] int SetShowCmd(int iShowCmd);
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [In, MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        [In] IntPtr pbc,
        [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [Out, MarshalAs(UnmanagedType.Interface, IidParameterIndex = 2)] out IShellItemImageFactory? ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(
        string lpszFile,
        int nIconIndex,
        IntPtr[]? phiconLarge,
        IntPtr[]? phiconSmall,
        uint nIcons);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    private const uint SHGFI_PIDL = 0x000000008;
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszName,
        IntPtr pbc,
        out IntPtr ppidl,
        uint sfgaoIn,
        out uint psfgaoOut);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        IntPtr pidl,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    private static readonly Guid ShellItemImageFactoryGuid = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
    private static readonly Guid ShellLinkClsid = new("00021401-0000-0000-C000-000000000046");

    public static void EnqueueIconLoad(
        string path,
        bool isDirectory,
        bool isApp,
        string? fallbackShellPath,
        Action<ImageSource?> callback)
    {
        if (TryGetCached(path, isDirectory, 64, allowThumbnail: false, out var cached))
        {
            callback(cached);
            return;
        }

        StaWorkQueue.Add(() =>
        {
            var img = GetIconOnSta(path, isDirectory, isApp, fallbackShellPath, 64, allowThumbnail: false);
            callback(img);
        });
    }

    public static ImageSource? GetIconSync(
        string path,
        bool isDirectory = false,
        bool isApp = false,
        string? fallbackShellPath = null,
        int size = 64,
        bool allowThumbnail = false)
    {
        if (TryGetCached(path, isDirectory, size, allowThumbnail, out var cached))
            return cached;

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return GetIconOnSta(path, isDirectory, isApp, fallbackShellPath, size, allowThumbnail);
        }

        ImageSource? result = null;
        using var done = new ManualResetEventSlim(false);
        StaWorkQueue.Add(() =>
        {
            try
            {
                result = GetIconOnSta(path, isDirectory, isApp, fallbackShellPath, size, allowThumbnail);
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait(TimeSpan.FromMilliseconds(1500));
        return result;
    }

    private static string BuildCacheKey(string path, bool isDirectory, int size, bool allowThumbnail)
    {
        string ext = path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            ? path
            : Path.GetExtension(path);

        bool uniquePerItem = isDirectory
            || path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            || allowThumbnail
            || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".url", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ico", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".msc", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".cpl", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".appref-ms", StringComparison.OrdinalIgnoreCase);

        return uniquePerItem
            ? $"{path}|{size}|{allowThumbnail}"
            : $"ext:{ext}|{size}";
    }

    private static bool TryGetCached(string path, bool isDirectory, int size, bool allowThumbnail, out ImageSource? icon)
    {
        icon = null;
        if (string.IsNullOrWhiteSpace(path)) return false;
        string key = BuildCacheKey(path, isDirectory, size, allowThumbnail);
        return IconCache.TryGetValue(key, out icon);
    }

    private static ImageSource? GetIconOnSta(
        string path,
        bool isDirectory,
        bool isApp,
        string? fallbackShellPath,
        int size,
        bool allowThumbnail)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        string cacheKey = BuildCacheKey(path, isDirectory, size, allowThumbnail);
        if (IconCache.TryGetValue(cacheKey, out var existing))
            return existing;

        ImageSource? icon = null;
        string ext = path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : Path.GetExtension(path);

        // 1. Direct .url shortcut icon extraction (Steam / Epic Games / Web apps)
        if (ext.Equals(".url", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            icon = TryExtractUrlShortcutIcon(path);
            if (icon == null && !string.IsNullOrWhiteSpace(fallbackShellPath))
            {
                icon = TryGetShellItemImage(fallbackShellPath, size, useThumbnailFlag: true, rejectBlankAppIcon: true);
            }
            if (icon != null) IconCache[cacheKey] = icon;
            return icon;
        }

        // 2. Direct .lnk shortcut IconLocation / Target extraction (fixes PWA, Play Games, Discord/Postman Squirrel .lnk)
        if (icon == null && ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            icon = TryExtractLnkIcon(path, size, out bool targetExplicitlyMissing);
            if (icon == null && targetExplicitlyMissing)
            {
                if (!string.IsNullOrWhiteSpace(fallbackShellPath))
                {
                    icon = TryGetShellItemImage(fallbackShellPath, size, useThumbnailFlag: true, rejectBlankAppIcon: true);
                }
                if (icon != null) IconCache[cacheKey] = icon;
                return icon;
            }
        }

        // 3. Direct .ico file high-res frame load
        if (icon == null && ext.Equals(".ico", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            icon = TryLoadIcoFile(path, size);
        }

        // 4. ShellItemImageFactory (On STA thread! Never pass SIIGBF_ICONONLY for shell:AppsFolder packaged apps)
        if (icon == null)
        {
            bool isShellApp = path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
            icon = TryGetShellItemImage(path, size, allowThumbnail || isShellApp, rejectBlankAppIcon: isApp);
        }

        // 5. Fallback to shell:AppsFolder entry if a .lnk/.url shortcut had a broken/missing icon on disk
        if (icon == null && !string.IsNullOrWhiteSpace(fallbackShellPath))
        {
            icon = TryGetShellItemImage(fallbackShellPath, size, useThumbnailFlag: true, rejectBlankAppIcon: true);
        }

        // 6. SHGetFileInfo fallback (rejecting generic blank-paper icon for Applications so UI shows clean App glyph instead)
        if (icon == null && !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            icon = TryGetShFileInfoIcon(path, isDirectory, rejectBlankIcon: isApp);
        }

        if (icon != null)
        {
            IconCache[cacheKey] = icon;
        }

        return icon;
    }

    private static ImageSource? TryExtractUrlShortcutIcon(string urlFilePath)
    {
        try
        {
            string? iconFile = null;
            string? urlValue = null;
            int iconIndex = 0;

            foreach (string line in File.ReadLines(urlFilePath))
            {
                if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                {
                    iconFile = Environment.ExpandEnvironmentVariables(line["IconFile=".Length..].Trim().Trim('"'));
                }
                else if (line.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase))
                {
                    _ = int.TryParse(line["IconIndex=".Length..].Trim(), out iconIndex);
                }
                else if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                {
                    urlValue = line["URL=".Length..].Trim();
                }
            }

            if (!string.IsNullOrWhiteSpace(iconFile) && File.Exists(iconFile))
            {
                return TryExtractFromIconLocation(iconFile, iconIndex, 64);
            }

            // Web http/https links without a custom IconFile use the user's default browser icon
            if (!string.IsNullOrWhiteSpace(urlValue) &&
                (urlValue.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 urlValue.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                return GetDefaultBrowserIcon();
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    private static ImageSource? GetDefaultBrowserIcon()
    {
        const string key = "special:default_browser";
        if (IconCache.TryGetValue(key, out var cached))
            return cached;

        var shinfo = new SHFILEINFO();
        IntPtr res = SHGetFileInfo(".html", FILE_ATTRIBUTE_NORMAL, ref shinfo, (uint)Marshal.SizeOf(shinfo),
            SHGFI_ICON | SHGFI_LARGEICON | SHGFI_USEFILEATTRIBUTES);

        if (res != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
        {
            try
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(shinfo.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                IconCache[key] = bmp;
                return bmp;
            }
            finally
            {
                NativeMethods.DestroyIcon(shinfo.hIcon);
            }
        }
        return null;
    }

    private static ImageSource? TryExtractLnkIcon(string lnkPath, int size, out bool targetExplicitlyMissing)
    {
        targetExplicitlyMissing = false;
        object? linkObj = null;
        try
        {
            Type? linkType = Type.GetTypeFromCLSID(ShellLinkClsid);
            if (linkType == null) return null;

            linkObj = Activator.CreateInstance(linkType);
            if (linkObj is not IPersistFile persistFile || linkObj is not IShellLinkW shellLink)
                return null;

            if (persistFile.Load(lnkPath, 0) != 0)
                return null;

            string? iconPath = null;
            var iconSb = new StringBuilder(512);
            if (shellLink.GetIconLocation(iconSb, iconSb.Capacity, out int iconIndex) == 0 && iconSb.Length > 0)
            {
                iconPath = Environment.ExpandEnvironmentVariables(iconSb.ToString().Trim().Trim('"'));
                if (File.Exists(iconPath))
                {
                    var fromIconLoc = TryExtractFromIconLocation(iconPath, iconIndex, size);
                    if (fromIconLoc != null) return fromIconLoc;
                }
            }

            var targetSb = new StringBuilder(512);
            if (shellLink.GetPath(targetSb, targetSb.Capacity, IntPtr.Zero, 0) == 0 && targetSb.Length > 0)
            {
                string targetPath = Environment.ExpandEnvironmentVariables(targetSb.ToString().Trim().Trim('"'));
                if (File.Exists(targetPath))
                {
                    var fromTarget = TryExtractFromIconLocation(targetPath, 0, size)
                                  ?? TryGetShellItemImage(targetPath, size, useThumbnailFlag: false, rejectBlankAppIcon: true);
                    if (fromTarget != null) return fromTarget;
                }
                else if (!Directory.Exists(targetPath))
                {
                    targetExplicitlyMissing = true;
                }
            }
            else if (!string.IsNullOrWhiteSpace(iconPath) && !File.Exists(iconPath))
            {
                targetExplicitlyMissing = true;
            }
        }
        catch
        {
            // Ignore
        }
        finally
        {
            if (linkObj != null && Marshal.IsComObject(linkObj))
                Marshal.ReleaseComObject(linkObj);
        }

        return null;
    }

    private static ImageSource? TryExtractFromIconLocation(string filePath, int iconIndex, int size)
    {
        string ext = Path.GetExtension(filePath);
        if (ext.Equals(".ico", StringComparison.OrdinalIgnoreCase))
        {
            var ico = TryLoadIcoFile(filePath, size);
            if (ico != null) return ico;
        }

        if (ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            return TryLoadBitmapFile(filePath, size);
        }

        try
        {
            IntPtr[] large = new IntPtr[1];
            uint extracted = ExtractIconEx(filePath, iconIndex, large, null, 1);
            if (extracted > 0 && large[0] != IntPtr.Zero)
            {
                try
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(
                        large[0],
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();
                    return bmp;
                }
                finally
                {
                    NativeMethods.DestroyIcon(large[0]);
                }
            }
        }
        catch
        {
            // Ignore
        }

        return TryGetShFileInfoIcon(filePath, isDirectory: false, rejectBlankIcon: true);
    }

    private static ImageSource? TryLoadIcoFile(string icoPath, int targetSize)
    {
        try
        {
            using var stream = new FileStream(icoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var bestFrame = decoder.Frames
                .OrderBy(f => f.PixelWidth >= targetSize ? 0 : 1)
                .ThenBy(f => Math.Abs(f.PixelWidth - targetSize))
                .FirstOrDefault();

            if (bestFrame != null)
            {
                bestFrame.Freeze();
                return bestFrame;
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    private static ImageSource? TryLoadBitmapFile(string imagePath, int targetSize)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(imagePath, UriKind.Absolute);
            bmp.DecodePixelWidth = targetSize;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? TryGetShellItemImage(string path, int size, bool useThumbnailFlag, bool rejectBlankAppIcon)
    {
        try
        {
            if (rejectBlankAppIcon)
            {
                if (!path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) &&
                    !File.Exists(path) && !Directory.Exists(path))
                {
                    return null;
                }

                if (IsBlankSystemIcon(path))
                {
                    return null;
                }
            }

            int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ShellItemImageFactoryGuid, out var factory);
            if (hr != 0 || factory == null) return null;

            SIIGBF flags = useThumbnailFlag
                ? SIIGBF.SIIGBF_BIGGERSIZEOK
                : (SIIGBF.SIIGBF_ICONONLY | SIIGBF.SIIGBF_BIGGERSIZEOK);

            hr = factory.GetImage(new SIZE(size, size), flags, out IntPtr hBitmap);
            if (hr != 0 && !useThumbnailFlag)
            {
                // Retry without ICONONLY for packaged / MSI shortcuts
                hr = factory.GetImage(new SIZE(size, size), SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
            }
            Marshal.ReleaseComObject(factory);

            if (hr == 0 && hBitmap != IntPtr.Zero)
            {
                try
                {
                    var bmp = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap,
                        IntPtr.Zero,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();
                    return bmp;
                }
                finally
                {
                    NativeMethods.DeleteObject(hBitmap);
                }
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    private static ImageSource? TryGetShFileInfoIcon(string path, bool isDirectory, bool rejectBlankIcon)
    {
        try
        {
            var shinfo = new SHFILEINFO();
            uint attrs = isDirectory ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
            uint flags = SHGFI_ICON | SHGFI_LARGEICON | SHGFI_SYSICONINDEX;
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                if (rejectBlankIcon) return null;
                flags |= SHGFI_USEFILEATTRIBUTES;
            }

            IntPtr res = SHGetFileInfo(path, attrs, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
            if (res != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
            {
                try
                {
                    if (rejectBlankIcon && IsBlankIconIndex(shinfo.iIcon))
                    {
                        return null;
                    }

                    var bmp = Imaging.CreateBitmapSourceFromHIcon(
                        shinfo.hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();
                    return bmp;
                }
                finally
                {
                    NativeMethods.DestroyIcon(shinfo.hIcon);
                }
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    private static bool IsBlankIconIndex(int iIcon)
        => iIcon == 0 || iIcon == 2 || iIcon == GetBlankFileIconIndex();

    private static bool IsBlankSystemIcon(string path)
    {
        try
        {
            var shinfo = new SHFILEINFO();
            if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                if (SHParseDisplayName(path, IntPtr.Zero, out IntPtr pidl, 0, out _) == 0 && pidl != IntPtr.Zero)
                {
                    try
                    {
                        IntPtr res = SHGetFileInfo(pidl, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), SHGFI_PIDL | SHGFI_SYSICONINDEX);
                        if (res != IntPtr.Zero)
                        {
                            return IsBlankIconIndex(shinfo.iIcon);
                        }
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(pidl);
                    }
                }
                return false;
            }
            else
            {
                IntPtr res = SHGetFileInfo(path, FILE_ATTRIBUTE_NORMAL, ref shinfo, (uint)Marshal.SizeOf(shinfo), SHGFI_SYSICONINDEX);
                if (res != IntPtr.Zero)
                {
                    return IsBlankIconIndex(shinfo.iIcon);
                }
            }
        }
        catch
        {
            // Ignore
        }
        return false;
    }

    private static int GetBlankFileIconIndex()
    {
        if (_blankFileIconIndex.HasValue)
            return _blankFileIconIndex.Value;

        var shinfo = new SHFILEINFO();
        IntPtr res = SHGetFileInfo(
            @"C:\__winfind_unknown_extensionless_file__",
            FILE_ATTRIBUTE_NORMAL,
            ref shinfo,
            (uint)Marshal.SizeOf(shinfo),
            SHGFI_SYSICONINDEX | SHGFI_USEFILEATTRIBUTES);

        _blankFileIconIndex = res != IntPtr.Zero ? shinfo.iIcon : 0;
        return _blankFileIconIndex.Value;
    }
}
