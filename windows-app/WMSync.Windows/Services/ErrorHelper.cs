using System.IO;

namespace WMSync.Windows.Services;

public sealed record FriendlyError(string Summary, string Solution, string TechnicalDetails);

/// <summary>
/// Maps raw exceptions into user-friendly, localized explanations and actionable fixes.
/// </summary>
public static class ErrorHelper
{
    public static FriendlyError Classify(Exception ex, LocalizationService loc)
    {
        var msg = ex.Message ?? string.Empty;

        if (msg.Contains("Minecraft appears to be running", StringComparison.OrdinalIgnoreCase))
        {
            return new FriendlyError(
                loc.Get("ErrMinecraftRunning"),
                loc.Get("FixMinecraftRunning"),
                msg);
        }

        if (ex is UnauthorizedAccessException ||
            msg.Contains("Access to the path", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("being used by another process", StringComparison.OrdinalIgnoreCase))
        {
            return new FriendlyError(
                loc.Get("ErrAccessDenied"),
                loc.Get("FixAccessDenied"),
                msg);
        }

        if (ex is FileNotFoundException && msg.Contains("rclone", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("rclone.exe was not found", StringComparison.OrdinalIgnoreCase))
        {
            return new FriendlyError(
                loc.Get("ErrRcloneMissing"),
                loc.Get("FixRcloneMissing"),
                msg);
        }

        if (msg.Contains("is not connected", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("rclone authorize failed", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("rclone config create failed", StringComparison.OrdinalIgnoreCase))
        {
            return new FriendlyError(
                loc.Get("ErrCloudNotConnected"),
                loc.Get("FixCloudNotConnected"),
                msg);
        }

        if (ex is InvalidDataException ||
            msg.Contains(".READY", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains(".manifest.json", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("SHA-256", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains(".mcworld archive is invalid", StringComparison.OrdinalIgnoreCase))
        {
            return new FriendlyError(
                loc.Get("ErrPackageInvalid"),
                loc.Get("FixPackageInvalid"),
                msg);
        }

        if (ex is ArgumentException ||
            msg.Contains("Cloud World Name", StringComparison.OrdinalIgnoreCase))
        {
            return new FriendlyError(
                loc.Get("ErrInvalidWorldName"),
                loc.Get("FixInvalidWorldName"),
                msg);
        }

        return new FriendlyError(
            loc.Get("ErrGeneric"),
            loc.Get("FixGeneric"),
            msg);
    }
}
