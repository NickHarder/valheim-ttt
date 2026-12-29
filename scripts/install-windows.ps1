<#
.SYNOPSIS
    1-click Windows installer/updater for ValheimTTT (Trouble in Terrorist Town for Valheim 1.0).

.DESCRIPTION
    Compatible with Windows PowerShell 5.1+ and PowerShell 7+.
    Auto-discovers active r2modman profiles, Gale profiles, or Steam Valheim installs,
    installs/updates ValheimTTT.dll into BepInEx/plugins/ValheimTTT/ValheimTTT.dll with
    SHA-256 verification, and checks or installs denikson-BepInExPack_Valheim and
    ValheimModding-Jotunn (2.30.3+).

.PARAMETER ProfilePath
    Explicit path to an r2modman/Gale profile directory (contains BepInEx/).

.PARAMETER ZipPath
    Explicit path to a local ValheimTTT-*.zip release archive.

.PARAMETER Version
    Release version to install when downloading from GitHub Releases (default: "latest", or e.g. "3.1.0").

.PARAMETER GameDir
    Explicit path to a Steam Valheim installation directory.

.PARAMETER DryRun
    Show resolved target, source, and dependency plan without downloading or modifying any files.

.EXAMPLE
    .\scripts\install-windows.ps1

.EXAMPLE
    .\scripts\install-windows.ps1 -ProfilePath "$env:APPDATA\r2modmanPlus-local\Valheim\profiles\TTT"

.EXAMPLE
    .\scripts\install-windows.ps1 -ZipPath ".\dist\ValheimTTT-3.1.0.zip" -DryRun
#>

[CmdletBinding()]
param(
    [string]$ProfilePath,
    [string]$ZipPath,
    [string]$Version = "latest",
    [string]$GameDir,
    [switch]$DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Ensure TLS 1.2+ on Windows PowerShell 5.1.
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
} catch {
    # Ignore on runtimes that manage TLS automatically.
}

Add-Type -AssemblyName System.IO.Compression.FileSystem

$GitHubRepo = "NickHarder/valheim-ttt"
$MinJotunnVersion = [Version]"2.30.3"
$ThunderstoreBepInExApi = "https://thunderstore.io/api/experimental/package/denikson/BepInExPack_Valheim/"
$ThunderstoreJotunnApi = "https://thunderstore.io/api/experimental/package/ValheimModding/Jotunn/"
$UserAgent = "ValheimTTT-WindowsInstaller/1.0"

function Write-Info {
    param([string]$Message)
    Write-Host "[install] $Message" -ForegroundColor Cyan
}

function Write-Ok {
    param([string]$Message)
    Write-Host "[install][OK] $Message" -ForegroundColor Green
}

function Write-Warn {
    param([string]$Message)
    Write-Host "[install][WARN] $Message" -ForegroundColor Yellow
}

function Get-FileSha256Hex {
    param([string]$Path)
    return (Get-FileHash -Path $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-StreamSha256Hex {
    param([System.IO.Stream]$Stream)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $hashBytes = $sha.ComputeHash($Stream)
        return ([System.BitConverter]::ToString($hashBytes) -replace '-', '').ToLowerInvariant()
    } finally {
        $sha.Dispose()
    }
}

function Verify-ZipSidecarSha256IfPresent {
    param([string]$ArchivePath)
    $sidecar = $ArchivePath + ".sha256"
    if (-not (Test-Path -LiteralPath $sidecar -PathType Leaf)) {
        return
    }
    $expectedSha = ((Get-Content -LiteralPath $sidecar -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
    $actualSha = Get-FileSha256Hex -Path $ArchivePath
    if ($actualSha -ne $expectedSha) {
        throw "SHA-256 verification failed for '$ArchivePath' against '$sidecar'! Expected $expectedSha, got $actualSha."
    }
    Write-Ok "Verified local archive SHA-256 against sidecar ($actualSha)"
}

function Parse-VersionSafe {
    param([string]$Raw)
    if ([string]::IsNullOrWhiteSpace($Raw)) {
        return $null
    }
    $m = [regex]::Match($Raw, '(\d+\.\d+\.\d+(?:\.\d+)?)')
    if (-not $m.Success) {
        return $null
    }
    try {
        return [Version]$m.Groups[1].Value
    } catch {
        return $null
    }
}

function Get-JotunnStatus {
    param([string]$TargetRoot)
    $pluginsDir = Join-Path $TargetRoot "BepInEx\plugins"
    if (-not (Test-Path -LiteralPath $pluginsDir -PathType Container)) {
        return [PSCustomObject]@{ Found = $false; Path = $null; Version = $null; MeetsMin = $false }
    }

    $found = Get-ChildItem -LiteralPath $pluginsDir -Recurse -Filter "Jotunn.dll" -File -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $found) {
        return [PSCustomObject]@{ Found = $false; Path = $null; Version = $null; MeetsMin = $false }
    }

    $verInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($found.FullName)
    $ver = Parse-VersionSafe $verInfo.FileVersion
    if ($null -eq $ver) {
        $ver = Parse-VersionSafe $verInfo.ProductVersion
    }

    $meets = $false
    if ($null -ne $ver -and $ver -ge $MinJotunnVersion) {
        $meets = $true
    }

    return [PSCustomObject]@{
        Found    = $true
        Path     = $found.FullName
        Version  = $ver
        MeetsMin = $meets
    }
}

function Test-BepInExPresent {
    param([string]$TargetRoot)
    $preloader = Join-Path $TargetRoot "BepInEx\core\BepInEx.Preloader.dll"
    return (Test-Path -LiteralPath $preloader -PathType Leaf)
}

function Find-SteamValheimDirs {
    $dirs = New-Object System.Collections.Generic.List[string]
    $defaultSteam = "C:\Program Files (x86)\Steam\steamapps\common\Valheim"
    if (Test-Path -LiteralPath $defaultSteam -PathType Container) {
        $dirs.Add($defaultSteam)
    }

    $vdfPath = "C:\Program Files (x86)\Steam\steamapps\libraryfolders.vdf"
    if (Test-Path -LiteralPath $vdfPath -PathType Leaf) {
        try {
            $vdfContent = Get-Content -LiteralPath $vdfPath -Raw
            $matches = [regex]::Matches($vdfContent, '"path"\s+"([^"]+)"')
            foreach ($m in $matches) {
                $libRoot = $m.Groups[1].Value -replace '\\\\', '\'
                $candidate = Join-Path $libRoot "steamapps\common\Valheim"
                if ((Test-Path -LiteralPath $candidate -PathType Container) -and (-not $dirs.Contains($candidate))) {
                    $dirs.Add($candidate)
                }
            }
        } catch {
            # Ignore malformed libraryfolders.vdf.
        }
    }

    return $dirs
}

function Find-ValheimTargets {
    $targets = New-Object System.Collections.Generic.List[PSCustomObject]

    if (-not [string]::IsNullOrWhiteSpace($env:APPDATA)) {
        $r2Root = Join-Path $env:APPDATA "r2modmanPlus-local\Valheim\profiles"
        if (Test-Path -LiteralPath $r2Root -PathType Container) {
            foreach ($dir in @(Get-ChildItem -LiteralPath $r2Root -Directory -ErrorAction SilentlyContinue)) {
                $targets.Add([PSCustomObject]@{
                    Type       = "r2modman"
                    Name       = $dir.Name
                    Path       = $dir.FullName
                    HasBepInEx = (Test-BepInExPresent $dir.FullName)
                    Jotunn     = (Get-JotunnStatus $dir.FullName)
                })
            }
        }

        $galeRoot = Join-Path $env:APPDATA "com.kesomannen.gale\valheim\profiles"
        if (Test-Path -LiteralPath $galeRoot -PathType Container) {
            foreach ($dir in @(Get-ChildItem -LiteralPath $galeRoot -Directory -ErrorAction SilentlyContinue)) {
                $targets.Add([PSCustomObject]@{
                    Type       = "Gale"
                    Name       = $dir.Name
                    Path       = $dir.FullName
                    HasBepInEx = (Test-BepInExPresent $dir.FullName)
                    Jotunn     = (Get-JotunnStatus $dir.FullName)
                })
            }
        }
    }

    foreach ($steamDir in (Find-SteamValheimDirs)) {
        $targets.Add([PSCustomObject]@{
            Type       = "Steam"
            Name       = "Valheim (Direct Steam)"
            Path       = $steamDir
            HasBepInEx = (Test-BepInExPresent $steamDir)
            Jotunn     = (Get-JotunnStatus $steamDir)
        })
    }

    return $targets
}

function Resolve-TargetProfile {
    if (-not [string]::IsNullOrWhiteSpace($ProfilePath)) {
        return [PSCustomObject]@{
            Type = "CustomProfile"
            Name = (Split-Path -Leaf $ProfilePath)
            Path = $ProfilePath
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($GameDir)) {
        return [PSCustomObject]@{
            Type = "Steam"
            Name = "Valheim (GameDir)"
            Path = $GameDir
        }
    }

    $candidates = @(Find-ValheimTargets)
    if ($candidates.Count -eq 0) {
        throw "Could not auto-discover any r2modman, Gale, or Steam Valheim installation. Re-run with -ProfilePath <path> or -GameDir <path>."
    }

    if ($candidates.Count -eq 1) {
        $chosen = $candidates[0]
        Write-Info "Auto-selected [$($chosen.Type)] $($chosen.Name): $($chosen.Path)"
        return $chosen
    }

    Write-Host ""
    Write-Host "Discovered Valheim profiles / installations:" -ForegroundColor White
    for ($i = 0; $i -lt $candidates.Count; $i++) {
        $c = $candidates[$i]
        $bepText = if ($c.HasBepInEx) { "BepInEx:OK" } else { "BepInEx:missing" }
        $jotText = if ($c.Jotunn.Found) {
            if ($c.Jotunn.Version) { "Jotunn:$($c.Jotunn.Version)" } else { "Jotunn:present" }
        } else {
            "Jotunn:missing"
        }
        Write-Host ("  [{0}] ({1}) {2}  [{3}, {4}]`n      {5}" -f ($i + 1), $c.Type, $c.Name, $bepText, $jotText, $c.Path)
    }
    Write-Host ""

    if ($DryRun) {
        Write-Info "DryRun mode: previewing selection [1] ($($candidates[0].Path)). Pass -ProfilePath to target another."
        return $candidates[0]
    }

    $selection = Read-Host "Select target number [1-$($candidates.Count)] (default: 1)"
    if ([string]::IsNullOrWhiteSpace($selection)) {
        return $candidates[0]
    }

    $idx = 0
    if (-not [int]::TryParse($selection.Trim(), [ref]$idx) -or $idx -lt 1 -or $idx -gt $candidates.Count) {
        throw "Invalid selection '$selection'. Expected a number between 1 and $($candidates.Count)."
    }
    return $candidates[$idx - 1]
}

function Find-LocalDistZip {
    param([string]$RequestedVersion)
    $scriptRoot = $PSScriptRoot
    if ([string]::IsNullOrWhiteSpace($scriptRoot)) {
        return $null
    }
    $repoRoot = Split-Path -Parent $scriptRoot
    $distDir = Join-Path $repoRoot "dist"
    if (-not (Test-Path -LiteralPath $distDir -PathType Container)) {
        return $null
    }

    if ($RequestedVersion -ne "latest") {
        $cleanVer = $RequestedVersion.TrimStart('v', 'V')
        $exact = Join-Path $distDir "ValheimTTT-$cleanVer.zip"
        if (Test-Path -LiteralPath $exact -PathType Leaf) {
            return $exact
        }
        return $null
    }

    $newest = Get-ChildItem -LiteralPath $distDir -Filter "ValheimTTT-*.zip" -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
    if ($null -ne $newest) {
        return $newest.FullName
    }
    return $null
}

function Resolve-ReleaseArchive {
    param([string]$TempDir)

    if (-not [string]::IsNullOrWhiteSpace($ZipPath)) {
        if (-not (Test-Path -LiteralPath $ZipPath -PathType Leaf)) {
            throw "Specified -ZipPath does not exist: $ZipPath"
        }
        $resolved = (Resolve-Path -LiteralPath $ZipPath).Path
        return [PSCustomObject]@{
            Source      = "LocalZip (-ZipPath)"
            LocalZip    = $resolved
            DownloadUrl = $null
            Sha256Url   = $null
            ReleaseTag  = $null
        }
    }

    $localDist = Find-LocalDistZip -RequestedVersion $Version
    if (-not [string]::IsNullOrWhiteSpace($localDist)) {
        return [PSCustomObject]@{
            Source      = "Local dist archive"
            LocalZip    = $localDist
            DownloadUrl = $null
            Sha256Url   = $null
            ReleaseTag  = $null
        }
    }

    $apiUrl = if ($Version -eq "latest") {
        "https://api.github.com/repos/$GitHubRepo/releases/latest"
    } else {
        $cleanVer = $Version.TrimStart('v', 'V')
        "https://api.github.com/repos/$GitHubRepo/releases/tags/v$cleanVer"
    }

    Write-Info "Querying GitHub Releases API: $apiUrl"
    if ($DryRun) {
        return [PSCustomObject]@{
            Source      = "GitHub Release ($Version)"
            LocalZip    = $null
            DownloadUrl = $apiUrl
            Sha256Url   = $null
            ReleaseTag  = $Version
        }
    }

    $headers = @{
        "Accept"     = "application/vnd.github+json"
        "User-Agent" = $UserAgent
    }
    $release = Invoke-RestMethod -Uri $apiUrl -Headers $headers -UseBasicParsing
    $zipAsset = $release.assets | Where-Object { $_.name -like "ValheimTTT-*.zip" } | Select-Object -First 1
    if ($null -eq $zipAsset) {
        throw "No ValheimTTT-*.zip asset found in GitHub release '$($release.tag_name)'."
    }
    $shaAsset = $release.assets | Where-Object { $_.name -eq ($zipAsset.name + ".sha256") } | Select-Object -First 1

    $downloadedZip = Join-Path $TempDir $zipAsset.name
    Write-Info "Downloading $($zipAsset.name) from $($zipAsset.browser_download_url)..."
    Invoke-WebRequest -Uri $zipAsset.browser_download_url -OutFile $downloadedZip -Headers @{ "User-Agent" = $UserAgent } -UseBasicParsing

    if ($null -ne $shaAsset) {
        $shaFile = Join-Path $TempDir $shaAsset.name
        Invoke-WebRequest -Uri $shaAsset.browser_download_url -OutFile $shaFile -Headers @{ "User-Agent" = $UserAgent } -UseBasicParsing
        $expectedSha = ((Get-Content -LiteralPath $shaFile -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
        $actualSha = Get-FileSha256Hex -Path $downloadedZip
        if ($actualSha -ne $expectedSha) {
            throw "SHA-256 verification failed for $($zipAsset.name)! Expected $expectedSha, got $actualSha."
        }
        Write-Ok "Verified release archive SHA-256 ($actualSha)"
    }

    return [PSCustomObject]@{
        Source      = "GitHub Release ($($release.tag_name))"
        LocalZip    = $downloadedZip
        DownloadUrl = $zipAsset.browser_download_url
        Sha256Url   = if ($null -ne $shaAsset) { $shaAsset.browser_download_url } else { $null }
        ReleaseTag  = $release.tag_name
    }
}

function Install-ThunderstoreBepInEx {
    param([string]$TargetRoot, [string]$TempDir)
    Write-Info "Fetching latest denikson-BepInExPack_Valheim from Thunderstore..."
    $pkg = Invoke-RestMethod -Uri $ThunderstoreBepInExApi -Headers @{ "User-Agent" = $UserAgent } -UseBasicParsing
    $url = $pkg.latest.download_url
    if ([string]::IsNullOrWhiteSpace($url)) {
        throw "Thunderstore API did not return a download_url for denikson-BepInExPack_Valheim."
    }

    $bepZip = Join-Path $TempDir "BepInExPack_Valheim.zip"
    $bepExtract = Join-Path $TempDir "bepinex_extract"
    Invoke-WebRequest -Uri $url -OutFile $bepZip -Headers @{ "User-Agent" = $UserAgent } -UseBasicParsing
    [System.IO.Compression.ZipFile]::ExtractToDirectory($bepZip, $bepExtract)

    $packRoot = Join-Path $bepExtract "BepInExPack_Valheim"
    if (-not (Test-Path -LiteralPath $packRoot -PathType Container)) {
        $packRoot = $bepExtract
    }

    Copy-Item -Path (Join-Path $packRoot "*") -Destination $TargetRoot -Recurse -Force
    Write-Ok "Installed denikson-BepInExPack_Valheim ($($pkg.latest.version_number)) into $TargetRoot"
}

function Install-ThunderstoreJotunn {
    param([string]$TargetRoot, [string]$TempDir)
    Write-Info "Fetching ValheimModding-Jotunn ($MinJotunnVersion+) from Thunderstore..."
    $pkg = Invoke-RestMethod -Uri $ThunderstoreJotunnApi -Headers @{ "User-Agent" = $UserAgent } -UseBasicParsing
    $url = $pkg.latest.download_url
    if ([string]::IsNullOrWhiteSpace($url)) {
        throw "Thunderstore API did not return a download_url for ValheimModding-Jotunn."
    }

    $jotZip = Join-Path $TempDir "ValheimModding-Jotunn.zip"
    $jotExtract = Join-Path $TempDir "jotunn_extract"
    Invoke-WebRequest -Uri $url -OutFile $jotZip -Headers @{ "User-Agent" = $UserAgent } -UseBasicParsing
    [System.IO.Compression.ZipFile]::ExtractToDirectory($jotZip, $jotExtract)

    $jotDestDir = Join-Path $TargetRoot "BepInEx\plugins\ValheimModding-Jotunn"
    New-Item -ItemType Directory -Path $jotDestDir -Force | Out-Null

    $jotPluginsSrc = Join-Path $jotExtract "plugins"
    if (Test-Path -LiteralPath $jotPluginsSrc -PathType Container) {
        Copy-Item -Path (Join-Path $jotPluginsSrc "*") -Destination $jotDestDir -Recurse -Force
    } else {
        $dlls = @(Get-ChildItem -LiteralPath $jotExtract -Recurse -Filter "Jotunn.dll" -File)
        if ($dlls.Count -eq 0) {
            throw "Downloaded Jotunn archive did not contain Jotunn.dll."
        }
        Copy-Item -Path $dlls[0].FullName -Destination (Join-Path $jotDestDir "Jotunn.dll") -Force
    }
    Write-Ok "Installed ValheimModding-Jotunn ($($pkg.latest.version_number)) into $jotDestDir"
}

function Prompt-YesNo {
    param([string]$Question, [bool]$DefaultYes = $true)
    $hint = if ($DefaultYes) { "[Y/n]" } else { "[y/N]" }
    $ans = Read-Host "$Question $hint"
    if ([string]::IsNullOrWhiteSpace($ans)) {
        return $DefaultYes
    }
    return ($ans.Trim().ToLowerInvariant().StartsWith("y"))
}

# ==============================================================================
# Main Installation Flow
# ==============================================================================
Write-Host "========================================================================" -ForegroundColor White
Write-Host " ValheimTTT — Windows 1-Click Installer" -ForegroundColor White
Write-Host "========================================================================" -ForegroundColor White

$target = Resolve-TargetProfile
$targetRoot = $target.Path
$pluginDestDir = Join-Path $targetRoot "BepInEx\plugins\ValheimTTT"
$pluginDestDll = Join-Path $pluginDestDir "ValheimTTT.dll"

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ValheimTTT-Install-" + [Guid]::NewGuid().ToString("N"))

try {
    if (-not $DryRun) {
        New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
    }

    $archiveInfo = Resolve-ReleaseArchive -TempDir $tempDir
    $hasBepInEx = Test-BepInExPresent -TargetRoot $targetRoot
    $jotunnStatus = Get-JotunnStatus -TargetRoot $targetRoot

    if ($DryRun) {
        Write-Host ""
        Write-Host "DRY-RUN PLAN (no files downloaded or modified):" -ForegroundColor Yellow
        Write-Host "  Target Profile   : [$($target.Type)] $targetRoot"
        Write-Host "  Mod Source       : $($archiveInfo.Source)"
        if ($archiveInfo.LocalZip) {
            Write-Host "  Archive Path     : $($archiveInfo.LocalZip)"
        } elseif ($archiveInfo.DownloadUrl) {
            Write-Host "  Release Endpoint : $($archiveInfo.DownloadUrl)"
        }
        Write-Host "  Plugin Dest      : $pluginDestDll"
        Write-Host ("  BepInEx Status   : " + $(if ($hasBepInEx) { "INSTALLED" } else { "MISSING (will offer to install denikson-BepInExPack_Valheim)" }))
        Write-Host ("  Jotunn 2.30.3+   : " + $(if ($jotunnStatus.MeetsMin) { "INSTALLED ($($jotunnStatus.Version) at $($jotunnStatus.Path))" } elseif ($jotunnStatus.Found) { "OUTDATED ($($jotunnStatus.Version) < $MinJotunnVersion)" } else { "MISSING (will offer to install ValheimModding-Jotunn)" }))
        Write-Host "========================================================================" -ForegroundColor White
        exit 0
    }

    # Verify local zip sidecar checksum if present beside local archive.
    if ($archiveInfo.Source -like "Local*") {
        Verify-ZipSidecarSha256IfPresent -ArchivePath $archiveInfo.LocalZip
    }

    # 1. Extract plugins/ValheimTTT.dll into BepInEx/plugins/ValheimTTT/ValheimTTT.dll with SHA-256 verification.
    New-Item -ItemType Directory -Path $pluginDestDir -Force | Out-Null

    $zip = [System.IO.Compression.ZipFile]::OpenRead($archiveInfo.LocalZip)
    $dllInstalled = $false
    $expectedEntrySha = $null

    try {
        foreach ($entry in $zip.Entries) {
            $norm = $entry.FullName -replace '\\', '/'
            if ($norm.EndsWith("/")) {
                continue
            }

            if ($norm -ieq "plugins/ValheimTTT.dll" -or (Split-Path -Leaf $norm) -ieq "ValheimTTT.dll") {
                $entryStream = $entry.Open()
                try {
                    $expectedEntrySha = Get-StreamSha256Hex -Stream $entryStream
                } finally {
                    $entryStream.Dispose()
                }
                [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $pluginDestDll, $true)
                $dllInstalled = $true
                break
            }
        }
    } finally {
        $zip.Dispose()
    }

    if (-not $dllInstalled) {
        throw "Archive '$($archiveInfo.LocalZip)' did not contain plugins/ValheimTTT.dll."
    }

    $installedSha = Get-FileSha256Hex -Path $pluginDestDll
    if ($installedSha -ne $expectedEntrySha) {
        throw "SHA-256 verification failed for extracted ValheimTTT.dll! Expected $expectedEntrySha, got $installedSha."
    }
    Write-Ok "Installed & verified ValheimTTT.dll -> $pluginDestDll (sha256:$($installedSha.Substring(0,12)))"

    # 2. Check / install BepInExPack_Valheim.
    if (-not $hasBepInEx) {
        Write-Warn "BepInExPack_Valheim is not installed in '$targetRoot'."
        if (Prompt-YesNo "Download and install latest denikson-BepInExPack_Valheim from Thunderstore now?" $true) {
            try {
                Install-ThunderstoreBepInEx -TargetRoot $targetRoot -TempDir $tempDir
                $hasBepInEx = Test-BepInExPresent -TargetRoot $targetRoot
            } catch {
                Write-Warn "Automatic BepInEx download failed: $($_.Exception.Message)"
                Write-Warn "Please install 'denikson-BepInExPack_Valheim' via r2modman/Gale or https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/"
            }
        } else {
            Write-Warn "Skipped BepInEx install. Install 'denikson-BepInExPack_Valheim' before launching."
        }
    } else {
        Write-Ok "BepInExPack_Valheim detected."
    }

    # 3. Check / install Jotunn 2.30.3+.
    $jotunnStatus = Get-JotunnStatus -TargetRoot $targetRoot
    if (-not $jotunnStatus.MeetsMin) {
        if ($jotunnStatus.Found) {
            Write-Warn "Found Jotunn.dll ($($jotunnStatus.Version)) at '$($jotunnStatus.Path)', which is older than required $MinJotunnVersion."
        } else {
            Write-Warn "Jotunn ($MinJotunnVersion+) was not found under '$targetRoot\BepInEx\plugins'."
        }

        if (Prompt-YesNo "Download and install latest ValheimModding-Jotunn from Thunderstore now?" $true) {
            try {
                Install-ThunderstoreJotunn -TargetRoot $targetRoot -TempDir $tempDir
                $jotunnStatus = Get-JotunnStatus -TargetRoot $targetRoot
            } catch {
                Write-Warn "Automatic Jotunn download failed: $($_.Exception.Message)"
                Write-Warn "Please install 'ValheimModding-Jotunn' ($MinJotunnVersion+) via r2modman/Gale or https://thunderstore.io/c/valheim/p/ValheimModding/Jotunn/"
            }
        } else {
            Write-Warn "Skipped Jotunn install. Install 'ValheimModding-Jotunn' ($MinJotunnVersion+) before launching."
        }
    } else {
        Write-Ok "Jotunn $($jotunnStatus.Version) detected ($($jotunnStatus.Path))."
    }

    # 4. Print final summary with [F6] Host Setup & 2458/UDP voice instructions.
    Write-Host ""
    Write-Host "========================================================================" -ForegroundColor White
    Write-Host " Installation Summary" -ForegroundColor White
    Write-Host "========================================================================" -ForegroundColor White
    Write-Host " Target Profile : [$($target.Type)] $targetRoot"
    Write-Host " ValheimTTT DLL : $pluginDestDll"
    Write-Host " DLL SHA-256    : $installedSha (verified)"
    Write-Host (" BepInEx        : " + $(if ($hasBepInEx) { "READY" } else { "ACTION NEEDED" }))
    Write-Host (" Jotunn 2.30.3+ : " + $(if ($jotunnStatus.MeetsMin) { "READY ($($jotunnStatus.Version))" } else { "ACTION NEEDED" }))
    Write-Host ""
    if ($target.Type -eq "r2modman" -or $target.Type -eq "Gale") {
        Write-Host " Next step: Launch Valheim Modded from $($target.Type) using profile '$($target.Name)'." -ForegroundColor Green
    } else {
        Write-Host " Next step: Launch Valheim via Steam." -ForegroundColor Green
    }
    Write-Host ""
    Write-Host " Host Setup ([F6]):" -ForegroundColor Cyan
    Write-Host "   - ValheimTTT stays dormant in normal survival worlds to protect your saves."
    Write-Host "   - Create/join a world named 'TTT*' (e.g. TTT_Arena) or press [F6] in-game to"
    Write-Host "     open the Host Setup Wizard (modes, presets, bots, arenas, and /ttt_enable)."
    Write-Host ""
    Write-Host " 3D Opus Proximity & Traitor Radio Voice (2458/UDP):" -ForegroundColor Cyan
    Write-Host "   - Hold [V] for 3D proximity voice (<=30m) and [G] for Traitor/Infected radio."
    Write-Host "   - Hosts/servers must allow inbound UDP ports 2456-2458 (2458/UDP = voice relay)."
    Write-Host "   - Elevated PowerShell firewall rule for Windows hosts:"
    Write-Host '       New-NetFirewallRule -DisplayName "ValheimTTT Server + Voice (UDP)" -Direction Inbound -Protocol UDP -LocalPort 2456-2458 -Action Allow'
    Write-Host "   - Verify the HUD displays HELLO_ACK once connected to confirm 2458/UDP voice."
    Write-Host "========================================================================" -ForegroundColor White
} finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
