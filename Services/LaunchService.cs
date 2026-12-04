using System.Diagnostics;
using System.IO;
using WinFind.Models;

namespace WinFind.Services;

public static class LaunchService
{
    public static bool Execute(SearchItem item, bool runAsAdmin = false)
    {
        try
        {
            if (item.Category == SearchCategory.Calculation)
            {
                System.Windows.Clipboard.SetText(item.FullPath);
                return true;
            }

            if (item.IsShellApp)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{item.FullPath}\"",
                    UseShellExecute = true
                });
                return true;
            }

            var psi = new ProcessStartInfo
            {
                FileName = item.FullPath,
                Arguments = item.LaunchArguments ?? string.Empty,
                UseShellExecute = true
            };

            if (!item.FullPath.Contains(':') || File.Exists(item.FullPath))
            {
                string? dir = Path.GetDirectoryName(item.FullPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    psi.WorkingDirectory = dir;
                }
            }

            if (runAsAdmin && (item.Category is SearchCategory.Application or SearchCategory.SystemCommand or SearchCategory.RunCommand))
            {
                psi.Verb = "runas";
            }

            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool RevealInExplorer(SearchItem item)
    {
        try
        {
            if (item.Category == SearchCategory.Calculation || item.IsShellApp)
                return false;

            if (Directory.Exists(item.FullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{item.FullPath}\"") { UseShellExecute = true });
                return true;
            }

            if (File.Exists(item.FullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FullPath}\"") { UseShellExecute = true });
                return true;
            }
        }
        catch
        {
            // Ignore
        }
        return false;
    }
}
