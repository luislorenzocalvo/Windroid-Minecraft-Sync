using System.IO;

namespace WMSync.Windows.Services;

public sealed record DiscoveredWorld(string DisplayName, string FolderName, string FolderPath, string? IconPath);

/// <summary>
/// Discovers Minecraft Bedrock worlds from standard Windows GDK and UWP locations.
/// </summary>
public sealed class WorldDiscoveryService
{
    public static string GetWorldDisplayName(string worldPath)
    {
        if (string.IsNullOrWhiteSpace(worldPath))
        {
            return string.Empty;
        }

        var folderName = Path.GetFileName(worldPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var levelNameFile = Path.Combine(worldPath, "levelname.txt");
        if (File.Exists(levelNameFile))
        {
            var raw = File.ReadAllText(levelNameFile).Trim();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                return raw;
            }
        }

        return folderName;
    }

    public static string? GetWorldIconPath(string worldPath)
    {
        if (string.IsNullOrWhiteSpace(worldPath))
        {
            return null;
        }

        var iconPath = Path.Combine(worldPath, "world_icon.jpeg");
        return File.Exists(iconPath) ? iconPath : null;
    }

    public string? FindWorldsRootDirectory(string? selectedWorldPath)
    {
        if (!string.IsNullOrWhiteSpace(selectedWorldPath))
        {
            var trimmed = selectedWorldPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parent = Path.GetDirectoryName(trimmed);
            if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
            {
                return parent;
            }
        }

        // 1. Standard GDK / newer Bedrock Launcher location
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var gdkUsersDir = Path.Combine(appData, "Minecraft Bedrock", "Users");
        if (Directory.Exists(gdkUsersDir))
        {
            foreach (var userDir in Directory.GetDirectories(gdkUsersDir))
            {
                var worldsDir = Path.Combine(userDir, "games", "com.mojang", "minecraftWorlds");
                if (Directory.Exists(worldsDir))
                {
                    return worldsDir;
                }
            }
        }

        // 2. Legacy UWP location
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var uwpWorldsDir = Path.Combine(
            localAppData,
            "Packages",
            "Microsoft.MinecraftUWP_8wekyb3d8bbwe",
            "LocalState",
            "games",
            "com.mojang",
            "minecraftWorlds");
        return Directory.Exists(uwpWorldsDir) ? uwpWorldsDir : null;
    }

    public IReadOnlyList<DiscoveredWorld> DiscoverWorlds()
    {
        var results = new List<DiscoveredWorld>();

        // 1. Standard GDK / newer Bedrock Launcher location (%APPDATA%\Minecraft Bedrock\Users\<xuid>\games\com.mojang\minecraftWorlds)
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var gdkUsersDir = Path.Combine(appData, "Minecraft Bedrock", "Users");
        if (Directory.Exists(gdkUsersDir))
        {
            foreach (var userDir in Directory.GetDirectories(gdkUsersDir))
            {
                var worldsDir = Path.Combine(userDir, "games", "com.mojang", "minecraftWorlds");
                ScanWorldsDirectory(worldsDir, results);
            }
        }

        // 2. Legacy UWP location (%LOCALAPPDATA%\Packages\Microsoft.MinecraftUWP_8wekyb3d8bbwe\LocalState\games\com.mojang\minecraftWorlds)
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var uwpWorldsDir = Path.Combine(
            localAppData,
            "Packages",
            "Microsoft.MinecraftUWP_8wekyb3d8bbwe",
            "LocalState",
            "games",
            "com.mojang",
            "minecraftWorlds");
        ScanWorldsDirectory(uwpWorldsDir, results);

        return results;
    }

    private static void ScanWorldsDirectory(string worldsDir, ICollection<DiscoveredWorld> results)
    {
        if (!Directory.Exists(worldsDir))
        {
            return;
        }

        foreach (var dir in Directory.GetDirectories(worldsDir))
        {
            var levelDat = Path.Combine(dir, "level.dat");
            var dbDir = Path.Combine(dir, "db");
            if (!File.Exists(levelDat) || !Directory.Exists(dbDir))
            {
                continue;
            }

            var folderName = Path.GetFileName(dir);
            var displayName = GetWorldDisplayName(dir);
            var iconPath = GetWorldIconPath(dir);
            results.Add(new DiscoveredWorld(displayName, folderName, dir, iconPath));
        }
    }
}
