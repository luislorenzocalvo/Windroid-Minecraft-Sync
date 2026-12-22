using System.Text.Json.Serialization;

namespace WMSync.Windows.Models;

/// <summary>
/// Cross-platform package manifest aligned with v0.3.2 (.manifest.json + .READY).
/// </summary>
public sealed record WorldManifest(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("operation")] string Operation,
    [property: JsonPropertyName("created_at")] string CreatedAt,
    [property: JsonPropertyName("platform")] string Platform,
    [property: JsonPropertyName("world")] WorldMetadata World,
    [property: JsonPropertyName("snapshot")] SnapshotInfo Snapshot,
    [property: JsonPropertyName("device_id")] string? DeviceId = null,
    [property: JsonPropertyName("device_name")] string? DeviceName = null
);

public sealed record RemoteSnapshotInfo(
    string McworldName,
    string ManifestName,
    string ReadyName,
    string Platform,
    string? DeviceId,
    string? DeviceName,
    string CreatedAt,
    DateTimeOffset ModifiedAt,
    long SizeBytes,
    bool IsCurrentDevice,
    string CloudWorldName = "",
    string? WorldDisplayName = null
);

public sealed record WorldMetadata(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("folder_name")] string FolderName,
    [property: JsonPropertyName("display_name")] string? DisplayName = null
);

public sealed record SnapshotInfo(
    [property: JsonPropertyName("filename")] string Filename,
    [property: JsonPropertyName("size_bytes")] long SizeBytes,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("format")] string Format = "mcworld"
);

public sealed record ReadyMarker(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("filename")] string Filename,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("manifest")] string Manifest,
    [property: JsonPropertyName("created_at")] string CreatedAt
);

public sealed record LocalBackupInfo(
    string Name,
    string FolderPath,
    DateTime ModifiedAt,
    bool IsImportRecovery
);

public sealed record OperationPhaseUpdate(
    int CurrentStep,
    int TotalSteps,
    string PhaseKey
);
