param(
    [string]$Abi = "arm64-v8a"
)

$ErrorActionPreference = "Stop"

$archMap = @{
    "arm64-v8a"   = "rclone-android-21-armv8a.gz"
    "armeabi-v7a" = "rclone-android-21-armv7a.gz"
    "x86_64"      = "rclone-android-21-x64.gz"
    "x86"         = "rclone-android-21-x86.gz"
}

if (-not $archMap.ContainsKey($Abi)) {
    throw "Unsupported ABI '$Abi'. Choose one of: $($archMap.Keys -join ', ')"
}

$url = "https://beta.rclone.org/test/testbuilds-latest/$($archMap[$Abi])"
$targetDir = Join-Path $PSScriptRoot "..\app\src\main\jniLibs\$Abi"
New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

$gzPath = Join-Path $env:TEMP $archMap[$Abi]
$outPath = Join-Path $targetDir "librclone.so"

Write-Host "[WMSync] Downloading $url ..."
Invoke-WebRequest -Uri $url -OutFile $gzPath -UseBasicParsing

Write-Host "[WMSync] Extracting to $outPath ..."
$inStream = [System.IO.File]::OpenRead($gzPath)
try {
    $gzipStream = New-Object System.IO.Compression.GZipStream($inStream, [System.IO.Compression.CompressionMode]::Decompress)
    try {
        $outStream = [System.IO.File]::Create($outPath)
        try {
            $gzipStream.CopyTo($outStream)
        } finally {
            $outStream.Close()
        }
    } finally {
        $gzipStream.Close()
    }
} finally {
    $inStream.Close()
}

Remove-Item $gzPath -Force -ErrorAction SilentlyContinue
Write-Host "[WMSync] Done: $outPath ($((Get-Item $outPath).Length) bytes)"
