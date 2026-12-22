using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WMSync.Windows.Models;

namespace WMSync.Windows.Services;

/// <summary>
/// Resolves unique, cloud-safe folder names per local Minecraft world.
/// </summary>
public static class WorldNameHelper
{
    private const int MaxCloudNameLength = 64;
    private static readonly Regex InvalidCloudChars = new(@"[<>:""/\\|?*\x00-\x1F]", RegexOptions.Compiled);
    private static readonly Regex MultiWhitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex AlphanumericOnly = new(@"[^A-Za-z0-9]", RegexOptions.Compiled);

    public static string NormalizeWorldPath(string worldPath)
        => worldPath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public static string SanitizeCloudWorldName(string? rawName, string fallback = "MyWorld")
    {
        var candidate = (rawName ?? string.Empty).Trim();
        candidate = candidate.Replace("..", " ");
        candidate = InvalidCloudChars.Replace(candidate, " ");
        candidate = MultiWhitespace.Replace(candidate, " ").Trim().Trim('.', ' ');

        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = (fallback ?? "MyWorld").Trim();
            candidate = candidate.Replace("..", " ");
            candidate = InvalidCloudChars.Replace(candidate, " ");
            candidate = MultiWhitespace.Replace(candidate, " ").Trim().Trim('.', ' ');
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return "MyWorld";
        }

        if (candidate.Length > MaxCloudNameLength)
        {
            candidate = candidate[..MaxCloudNameLength].Trim().Trim('.', ' ');
        }

        return string.IsNullOrWhiteSpace(candidate) ? "MyWorld" : candidate;
    }

    public static string ResolveCloudWorldName(
        AppSettings settings,
        string worldPath,
        string displayName,
        IEnumerable<DiscoveredWorld>? allWorlds = null)
    {
        settings.WorldCloudMappings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var normalizedPath = NormalizeWorldPath(worldPath);
        if (settings.WorldCloudMappings.TryGetValue(normalizedPath, out var existing) &&
            !string.IsNullOrWhiteSpace(existing))
        {
            return existing.Trim();
        }

        var folderName = Path.GetFileName(normalizedPath);
        var fallback = SanitizeCloudWorldName(folderName, "MyWorld");
        var baseName = SanitizeCloudWorldName(displayName, fallback);

        var usedByOtherPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in settings.WorldCloudMappings)
        {
            if (!string.Equals(NormalizeWorldPath(kvp.Key), normalizedPath, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(kvp.Value))
            {
                usedByOtherPaths.Add(kvp.Value.Trim());
            }
        }

        var hasDuplicateDisplayInDiscovered = false;
        if (allWorlds is not null)
        {
            foreach (var w in allWorlds)
            {
                if (string.Equals(NormalizeWorldPath(w.FolderPath), normalizedPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var otherFallback = SanitizeCloudWorldName(Path.GetFileName(NormalizeWorldPath(w.FolderPath)), "MyWorld");
                var otherBase = SanitizeCloudWorldName(w.DisplayName, otherFallback);
                if (string.Equals(otherBase, baseName, StringComparison.OrdinalIgnoreCase))
                {
                    hasDuplicateDisplayInDiscovered = true;
                    break;
                }
            }
        }

        var resolved = baseName;
        if (usedByOtherPaths.Contains(resolved) || hasDuplicateDisplayInDiscovered)
        {
            var suffix = BuildShortSuffix(folderName, normalizedPath);
            resolved = AppendSuffix(baseName, suffix);
            var counter = 2;
            while (usedByOtherPaths.Contains(resolved))
            {
                resolved = AppendSuffix(baseName, $"{suffix}{counter}");
                counter++;
            }
        }

        settings.WorldCloudMappings[normalizedPath] = resolved;
        return resolved;
    }

    private static string BuildShortSuffix(string folderName, string fullPath)
    {
        var cleaned = AlphanumericOnly.Replace(folderName ?? string.Empty, string.Empty);
        if (cleaned.Length >= 6)
        {
            return cleaned[..6];
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath));
        return Convert.ToHexString(hashBytes)[..6].ToLowerInvariant();
    }

    private static string AppendSuffix(string baseName, string suffix)
    {
        var maxBase = Math.Max(1, MaxCloudNameLength - suffix.Length - 1);
        var trimmed = baseName.Length > maxBase ? baseName[..maxBase].Trim().Trim('.', ' ') : baseName;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            trimmed = "World";
        }
        return $"{trimmed}_{suffix}";
    }
}
