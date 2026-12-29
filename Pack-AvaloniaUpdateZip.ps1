param (
    [string]$PublishDir = "..\..\artifacts\publish\pos",
    [string]$ZipOutput = "..\..\artifacts\logicpos.zip",
    [string]$ShareZip = "\\lproot\box.logicpulse.pt\latest\logicpos_windows.zip",
    # Installed versions up to 2.0.166 read this folder; keep both in step until none are left.
    [string]$LegacyShareZip = "\\lproot\box.logicpulse.pt\logicPOS\Installation.Windows\Avalonia\logicpos.zip",
    [switch]$SkipPublish,
    [string]$ProductVersion = "1.6.3"
)

$ErrorActionPreference = "Stop"

if (-not [System.IO.Path]::IsPathRooted($PublishDir)) {
    $PublishDir = Join-Path $PSScriptRoot $PublishDir
}
if (-not [System.IO.Path]::IsPathRooted($ZipOutput)) {
    $ZipOutput = Join-Path $PSScriptRoot $ZipOutput
}
$PublishDir = [System.IO.Path]::GetFullPath($PublishDir)
$ZipOutput = [System.IO.Path]::GetFullPath($ZipOutput)

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot "publish.ps1") -Configuration Release -OutputDir $PublishDir -ProductVersion $ProductVersion -ReleaseChannel retail
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

if (-not (Test-Path -LiteralPath (Join-Path $PublishDir "logicpos.exe"))) {
    throw "Publish folder missing logicpos.exe: $PublishDir"
}

function Get-LogicPosAppVersion {
    param([Parameter(Mandatory = $true)][string]$Directory)

    $dll = Join-Path $Directory "LogicPOS.App.dll"
    if (-not (Test-Path -LiteralPath $dll)) {
        $found = @(Get-ChildItem -LiteralPath $Directory -Recurse -Filter "LogicPOS.App.dll" -File -ErrorAction SilentlyContinue)
        if ($found.Count -eq 0) {
            throw "LogicPOS.App.dll not found under: $Directory"
        }
        $dll = $found[0].FullName
    }

    $info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dll)
    $version = $info.ProductVersion
    if ([string]::IsNullOrWhiteSpace($version)) {
        $version = $info.FileVersion
    }
    if ([string]::IsNullOrWhiteSpace($version)) {
        throw "LogicPOS.App.dll has no ProductVersion or FileVersion: $dll"
    }

    $version = $version.Trim().Trim([char]0)
    if ([string]::IsNullOrWhiteSpace($version)) {
        throw "LogicPOS.App.dll version is empty: $dll"
    }

    Write-Host "[INFO] LogicPOS.App.dll version: $version ($dll)"
    return $version
}

# version.txt follows the built assembly, including -SkipPublish. Do not use -ProductVersion here.
$versionText = Get-LogicPosAppVersion -Directory $PublishDir

# Staging copy without protected local settings/databases.
$stage = Join-Path $env:TEMP ("logicpos-update-zip-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    # Do not use -LiteralPath with wildcards — they are not expanded.
    Copy-Item -Path (Join-Path $PublishDir "*") -Destination $stage -Recurse -Force
    $stagedCount = @(Get-ChildItem -LiteralPath $stage -Force).Count
    if ($stagedCount -eq 0) {
        throw "Staging folder is empty after copy from: $PublishDir"
    }
    Write-Host "[INFO] Staged $stagedCount items from publish folder."

    $protectedNames = @(
        "appsettings.json",
        "appsettings.Development.json",
        "appsettings.Production.json",
        "hardware.id",
        "licence.dat",
        "license.dat"
    )
    Get-ChildItem -LiteralPath $stage -Recurse -File | ForEach-Object {
        $name = $_.Name
        $lower = $name.ToLowerInvariant()
        $drop = $protectedNames -contains $name -or
            $lower.StartsWith("appsettings.") -or
            $lower.EndsWith(".db") -or
            $lower.EndsWith(".db-wal") -or
            $lower.EndsWith(".db-shm") -or
            $lower.EndsWith(".sqlite") -or
            $lower.EndsWith(".sqlite-wal") -or
            $lower.EndsWith(".sqlite-shm")
        if ($drop) {
            Remove-Item -LiteralPath $_.FullName -Force
            Write-Host "[INFO] Excluded from update zip: $name"
        }
    }

    if (Test-Path -LiteralPath (Join-Path $stage "appsettings.json")) {
        throw "Refuse to pack update zip: appsettings.json is still present."
    }

    $zipDir = Split-Path -Parent $ZipOutput
    if (-not (Test-Path -LiteralPath $zipDir)) {
        New-Item -ItemType Directory -Path $zipDir -Force | Out-Null
    }
    if (Test-Path -LiteralPath $ZipOutput) {
        Remove-Item -LiteralPath $ZipOutput -Force
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $ZipOutput, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    if (-not (Test-Path -LiteralPath $ZipOutput)) {
        throw "Failed to create update zip: $ZipOutput"
    }

    $zip = [System.IO.Compression.ZipFile]::OpenRead($ZipOutput)
    try {
        $hits = @($zip.Entries | Where-Object { $_.FullName -match '(?i)appsettings' } | ForEach-Object FullName)
        if ($hits.Count -gt 0) {
            throw "Update zip still contains appsettings: $($hits -join ', ')"
        }
    }
    finally {
        $zip.Dispose()
    }

    $versionFile = Join-Path (Split-Path -Parent $ZipOutput) "version.txt"
    Set-Content -LiteralPath $versionFile -Value $versionText -Encoding ascii
    Write-Host "[INFO] Update version file: $versionFile ($versionText)"

    $shareTargets = @(
        @{ Zip = $ShareZip; Version = "logicpos_windows.version.txt" },
        @{ Zip = $LegacyShareZip; Version = "version.txt" }
    )
    foreach ($target in $shareTargets) {
        if ([string]::IsNullOrWhiteSpace($target.Zip)) { continue }
        $shareDir = Split-Path -Parent $target.Zip
        if (-not (Test-Path -LiteralPath $shareDir)) {
            throw "Share folder not reachable: $shareDir"
        }
        # The version goes last: it is what tells installed apps to download the zip.
        $shareVersion = Join-Path $shareDir $target.Version
        if (Test-Path -LiteralPath $target.Zip) {
            $backupName = "{0}.{1}.bak.zip" -f [System.IO.Path]::GetFileNameWithoutExtension($target.Zip), (Get-Date -Format "yyyyMMdd-HHmmss")
            Copy-Item -LiteralPath $target.Zip -Destination (Join-Path $shareDir $backupName) -Force
        }
        Copy-Item -LiteralPath $ZipOutput -Destination $target.Zip -Force
        Copy-Item -LiteralPath $versionFile -Destination $shareVersion -Force
        Write-Host "[INFO] Published update zip -> $($target.Zip)"
        Write-Host "[INFO] Published version -> $shareVersion"
    }

    $info = Get-Item -LiteralPath $ZipOutput
    Write-Host ("[INFO] Update zip OK: {0} ({1} MB) - no appsettings." -f $info.FullName, [math]::Round($info.Length / 1MB, 1))
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
