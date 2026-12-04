using System.IO;
using System.Text.Json;

namespace WinFind.Services;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Win = 1,
    Ctrl = 2,
    Alt = 4,
    Shift = 8
}

public sealed class AppSettings
{
    public bool ShowRecentApps { get; set; } = true;
    public HotkeyModifiers HotkeyModifiers { get; set; } = HotkeyModifiers.Win;
    public uint HotkeyVirtualKey { get; set; } = 0x20; // VK_SPACE
    public string HotkeyDisplayText { get; set; } = "Win + Space";
}

public sealed class SettingsService
{
    private readonly string _settingsPath;

    public AppSettings Current { get; private set; } = new();
    public event Action? SettingsChanged;

    public SettingsService()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinFind");
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                string json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null && loaded.HotkeyVirtualKey != 0)
                {
                    Current = loaded;
                    return;
                }
            }
        }
        catch
        {
            // Fallback to defaults
        }

        Current = new AppSettings();
    }

    public void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
            // Ignore
        }

        SettingsChanged?.Invoke();
    }

    public static string FormatHotkey(HotkeyModifiers mods, uint vk)
    {
        var parts = new List<string>();
        if (mods.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        if (mods.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (mods.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (mods.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");

        string keyName = vk switch
        {
            0x20 => "Space",
            0x09 => "Tab",
            0x0D => "Enter",
            0xC0 => "`",
            >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
            _ => System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)vk).ToString()
        };

        parts.Add(keyName);
        return string.Join(" + ", parts);
    }
}
