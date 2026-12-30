# Builds a self-contained, single-file, portable AudioHQ release and zips it.
# Output: release/AudioHQ-<version>-win-x64/AudioHQ.exe  and the matching .zip.
# Version is read from Directory.Build.props (the single source of truth).
#
# Safety / reproducibility:
#   - Keeps running instances and unrelated files in release folders intact.
#   - No hardcoded TFM path: publish goes to an explicit -o work folder, so a
#     retarget cannot silently point at stale bin/ output.
#   - Stages exactly AudioHQ.exe, checks its version, verifies the zip layout,
#     and only then replaces the previous release (a failed run keeps it).
$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent $PSScriptRoot          # repo root (tools/..)
$proj  = Join-Path $root 'src/AudioHQ.App/AudioHQ.App.csproj'
$props = Join-Path $root 'Directory.Build.props'

# Canonical version.
$verMatch = Select-String -Path $props -Pattern '<Version>([^<]+)</Version>'
if (-not $verMatch) { throw "Version not found in $props" }
$version = $verMatch.Matches[0].Groups[1].Value
Write-Host "AudioHQ version: $version"

$rid        = 'win-x64'
$relName    = "AudioHQ-$version-$rid"
$stageName  = 'AudioHQ.exe'
$releaseDir = Join-Path $root 'release'
$stageDir   = Join-Path $releaseDir $relName
$zipPath    = Join-Path $releaseDir "$relName-portable.zip"

if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part release version.' }
$scratch    = Join-Path $root '.claude-gui-temp/scratch/publish'
$workDir    = Join-Path $scratch ([guid]::NewGuid().ToString('N'))
$publishDir = Join-Path $workDir 'publish'
$newStage   = Join-Path $workDir $relName
$newZip     = Join-Path $workDir "$relName-portable.zip"

# Check the final absolute path before removing our private staging directory.
function Assert-ChildPath {
    param([string]$Parent, [string]$Child)
    $parentFull = [System.IO.Path]::GetFullPath($Parent).TrimEnd('\') + '\'
    $childFull  = [System.IO.Path]::GetFullPath($Child)
    if (-not $childFull.StartsWith($parentFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to touch path outside $parentFull : $childFull"
    }
}

function Install-ReleaseFile([string]$Source, [string]$Destination) {
    Assert-ChildPath -Parent $releaseDir -Child $Destination
    if ([IO.File]::Exists($Destination)) {
        [IO.File]::Replace($Source, $Destination, ($Source + '.previous'))
    } else {
        [IO.File]::Move($Source, $Destination)
    }
}

try {
    New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

    Write-Host "Publishing (self-contained, single-file, $rid)..."
    dotnet publish $proj -c Release -r $rid --self-contained true -o $publishDir `
      -p:PublishSingleFile=true `
      -p:IncludeNativeLibrariesForSelfExtract=true `
      -p:EnableCompressionInSingleFile=true `
      -p:PortableBuild=true `
      -p:Deterministic=true `
      -p:DebugType=none -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)" }

    $builtExe = Join-Path $publishDir $stageName
    if (-not (Test-Path -LiteralPath $builtExe -PathType Leaf)) {
        throw "publish output missing $stageName in $publishDir"
    }

    # Stage exactly AudioHQ.exe. Anything else publish emitted is reported so
    # it cannot silently drift into the portable package.
    $extras = @(Get-ChildItem -LiteralPath $publishDir -File | Where-Object { $_.Name -ne $stageName })
    if ($extras.Count -gt 0) {
        Write-Warning ("publish produced extra files (not staged): {0}" -f (($extras | ForEach-Object { $_.Name }) -join ', '))
    }
    New-Item -ItemType Directory -Path $newStage -Force | Out-Null
    Copy-Item -LiteralPath $builtExe -Destination (Join-Path $newStage $stageName)

    # Verify the staged exe really carries the canonical version.
    $stagedExe = Get-Item -LiteralPath (Join-Path $newStage $stageName)
    $vi = $stagedExe.VersionInfo
    $productVersion = [string]$vi.ProductVersion
    $fileVersion    = [string]$vi.FileVersion
    if ($productVersion.Split('+')[0] -ne $version) {
        throw ("Version mismatch: AudioHQ.exe reports ProductVersion '{0}', FileVersion '{1}', expected '{2}' from Directory.Build.props" -f $productVersion, $fileVersion, $version)
    }
    Write-Host ("Verified exe version: {0} (ProductVersion '{1}', FileVersion '{2}')" -f $version, $productVersion, $fileVersion)

    # Zip the named folder so unzip yields AudioHQ-<version>-win-x64\AudioHQ.exe.
    Compress-Archive -LiteralPath $newStage -DestinationPath $newZip -Force
    if (-not (Test-Path -LiteralPath $newZip -PathType Leaf)) { throw "zip was not created: $newZip" }

    # Verify the zip holds exactly the named folder and AudioHQ.exe.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($newZip)
    try {
        $entries = @($archive.Entries | ForEach-Object { $_.FullName -replace '\\', '/' } | Sort-Object)
    } finally {
        $archive.Dispose()
    }
    $expected = "$relName/$stageName"
    if ($entries.Count -ne 1 -or $entries[0] -ne $expected) {
        throw ("Zip content unexpected: {0} (expected only {1})" -f ($entries -join ', '), $expected)
    }

    # Replace the previous release only now that the new build is verified.
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null
    $target = Join-Path $stageDir $stageName
    Install-ReleaseFile $stagedExe.FullName $target
    try { Install-ReleaseFile $newZip $zipPath }
    catch {
        $previous = $stagedExe.FullName + '.previous'
        if ([IO.File]::Exists($previous)) { Install-ReleaseFile $previous $target }
        throw
    }

    $exe = Get-Item -LiteralPath (Join-Path $stageDir $stageName)
    $zip = Get-Item -LiteralPath $zipPath
    $zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    Write-Host ""
    Write-Host "Portable build ready:"
    Write-Host ("  Folder     : {0}" -f $stageDir)
    Write-Host ("  Exe        : {0:N1} MB (version {1})" -f ($exe.Length / 1MB), $version)
    Write-Host ("  Zip        : {0}" -f $zip.FullName)
    Write-Host ("               {0:N1} MB" -f ($zip.Length / 1MB))
    Write-Host ("  ZIP SHA256 : {0}" -f $zipHash)
} finally {
    # Work folder holds only temporary publish output, never the live release.
    Assert-ChildPath -Parent $scratch -Child $workDir
    if (Test-Path -LiteralPath $workDir) { Remove-Item -LiteralPath $workDir -Recurse -Force }
}
