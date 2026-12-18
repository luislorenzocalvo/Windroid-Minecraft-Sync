using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace WMSync.Windows.Services;

/// <summary>
/// Provides ZIP integrity verification and SHA-256 hashing aligned with v0.3.2.
/// </summary>
public sealed class WorldPackageService
{
    public bool VerifyZipReadable(string archivePath)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        var entries = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        var hasLevelDat = entries.Any(e => e.Equals("level.dat", StringComparison.OrdinalIgnoreCase) || e.EndsWith("/level.dat", StringComparison.OrdinalIgnoreCase));
        var hasDb = entries.Any(e => e.StartsWith("db/", StringComparison.OrdinalIgnoreCase) || e.Contains("/db/", StringComparison.OrdinalIgnoreCase));
        return hasLevelDat && hasDb;
    }

    public string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hashBytes = SHA256.HashData(stream);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
