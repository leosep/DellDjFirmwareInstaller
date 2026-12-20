# Builds the x64 MSI installer with WiX Toolset 6.
#   1. Publishes the app as a single self-contained executable (win-x64).
#   2. Prepares installer\stage with app + firmware + driver + docs.
#   3. Generates installer\generated\Harvest.wxs with components for every file.
#   4. Builds dist\installer\DellDjFirmwareInstaller-1.1.0-x64.msi
#
# Requirements: .NET 9 SDK and WiX 6 (dotnet tool install --global wix).
param(
    [switch]$SkipPublish
)
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path (Join-Path $root "DellDjFirmwareInstaller.sln"))) { $root = (Get-Location).Path }
Set-Location $root

$wix = (Get-Command wix -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
if (-not $wix) {
    $candidate = Join-Path $env:USERPROFILE ".dotnet\tools\wix.exe"
    if (Test-Path $candidate) { $wix = $candidate }
}
if (-not $wix) {
    throw "WiX not found. Install it with: dotnet tool install --global wix"
}

$publishDir = Join-Path $root "dist\publish\win-x64"
if (-not $SkipPublish) {
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
    Write-Host "== Publishing self-contained app (win-x64, single file) =="
    dotnet publish "src\DellDjFirmwareInstaller\DellDjFirmwareInstaller.csproj" -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -p:DebugSymbols=false -o $publishDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with code $LASTEXITCODE" }
}

$exe = Join-Path $publishDir "DellDjFirmwareInstaller.exe"
if (-not (Test-Path $exe)) { throw "$exe does not exist. Run without -SkipPublish." }

$stage = Join-Path $root "installer\stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

Write-Host "== Preparing stage =="
Copy-Item (Join-Path $publishDir "*") $stage -Recurse -Force
New-Item -ItemType Directory -Force -Path (Join-Path $stage "firmware\official"), (Join-Path $stage "driver\ctpdusb2-x86"), (Join-Path $stage "driver\winusb-x64"), (Join-Path $stage "docs") | Out-Null
Copy-Item (Join-Path $root "firmware\official\*") (Join-Path $stage "firmware\official") -Force
Copy-Item (Join-Path $root "driver\ctpdusb2-x86\*") (Join-Path $stage "driver\ctpdusb2-x86") -Force
Copy-Item (Join-Path $root "driver\winusb-x64\*") (Join-Path $stage "driver\winusb-x64") -Force
Copy-Item (Join-Path $root "docs\*") (Join-Path $stage "docs") -Force
Copy-Item (Join-Path $root "README.md") $stage -Force
Copy-Item (Join-Path $root "docs\ROLLBACK.md") (Join-Path $stage "ROLLBACK.txt") -Force

# ---- Generate Harvest.wxs ----
Write-Host "== Generating WiX components =="
$generatedDir = Join-Path $root "installer\generated"
New-Item -ItemType Directory -Force -Path $generatedDir | Out-Null
$harvestPath = Join-Path $generatedDir "Harvest.wxs"

$files = @(Get-ChildItem $stage -Recurse -File | Sort-Object FullName)
if ($files.Count -eq 0) { throw "Stage is empty." }

function Get-RelPath([string]$base, [string]$full) {
    $b = $base.TrimEnd('\', '/') + '\'
    if ($full.StartsWith($b, [System.StringComparison]::OrdinalIgnoreCase)) { return $full.Substring($b.Length) }
    return $full
}
$md5 = [System.Security.Cryptography.MD5]::Create()
function Get-HexMd5([string]$text) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($text.ToLowerInvariant())
    return ([System.BitConverter]::ToString($md5.ComputeHash($bytes)) -replace '-', '').ToLowerInvariant()
}
function Get-DirId([string]$relPath) {
    if ([string]::IsNullOrEmpty($relPath)) { return "INSTALLFOLDER" }
    return "Dir_" + (($relPath -replace '[\\/]', '_') -replace '[^A-Za-z0-9_]', '_')
}

$dirs = New-Object System.Collections.Generic.HashSet[string]
foreach ($f in $files) {
    $rel = Get-RelPath $stage $f.FullName
    $d = [System.IO.Path]::GetDirectoryName($rel)
    while (-not [string]::IsNullOrEmpty($d) -and $d -ne ".") {
        $norm = $d -replace '\\', '/'
        if (-not $dirs.Add($norm)) { break }
        $d = [System.IO.Path]::GetDirectoryName($d)
    }
}

function Write-DirTree([string]$prefix, [int]$depth, [System.Text.StringBuilder]$out) {
    $children = @($dirs | Where-Object { $_.StartsWith($prefix) -and ($_.Length -gt $prefix.Length) -and ($_.Substring($prefix.Length).TrimEnd('/') -notmatch '/') } | Sort-Object)
    $indent = '      ' + ('  ' * $depth)
    foreach ($rel in $children) {
        $name = ($rel -split '/')[-1]
        [void]$out.AppendLine("$indent<Directory Id=`"$(Get-DirId $rel)`" Name=`"$name`">")
        Write-DirTree ($rel + '/') ($depth + 1) $out
        [void]$out.AppendLine("$indent</Directory>")
    }
}

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
[void]$sb.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
[void]$sb.AppendLine('  <Fragment>')
[void]$sb.AppendLine('    <DirectoryRef Id="INSTALLFOLDER">')
Write-DirTree '' 0 $sb
[void]$sb.AppendLine('    </DirectoryRef>')
[void]$sb.AppendLine('  </Fragment>')
[void]$sb.AppendLine('  <Fragment>')
[void]$sb.AppendLine('    <ComponentGroup Id="AppFiles">')
$index = 0
foreach ($f in $files) {
    $index++
    $rel = Get-RelPath $stage $f.FullName
    $dirRel = [System.IO.Path]::GetDirectoryName($rel)
    if ($dirRel -eq ".") { $dirRel = "" }
    $dirRel = $dirRel -replace '\\', '/'
    $dirId = Get-DirId $dirRel
    $h = Get-HexMd5 $rel
    $compId = "cmp_" + $h.Substring(0, 20)
    $fileId = "fil_" + $h.Substring(0, 20)
    $guid = "{0}-{1}-{2}-{3}-{4}" -f $h.Substring(0, 8), $h.Substring(8, 4), $h.Substring(12, 4), $h.Substring(16, 4), $h.Substring(20, 12)
    $src = [System.Security.SecurityElement]::Escape($f.FullName)
    [void]$sb.AppendLine("      <Component Id=`"$compId`" Directory=`"$dirId`" Guid=`"{$guid}`">")
    [void]$sb.AppendLine("        <File Id=`"$fileId`" KeyPath=`"yes`" Source=`"$src`" />")
    [void]$sb.AppendLine('      </Component>')
}
[void]$sb.AppendLine('    </ComponentGroup>')
[void]$sb.AppendLine('  </Fragment>')
[void]$sb.AppendLine('</Wix>')
[System.IO.File]::WriteAllText($harvestPath, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "  Files in installer: $($files.Count) (manifest: $harvestPath)"

# ---- Build MSI ----
$outDir = Join-Path $root "dist\installer"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$msiPath = Join-Path $outDir "DellDjFirmwareInstaller-1.1.0-x64.msi"
if (Test-Path $msiPath) { Remove-Item $msiPath -Force }

Write-Host "== Building MSI with WiX =="
& $wix build -arch x64 -dcl high -o $msiPath (Join-Path $root "installer\Product.wxs") $harvestPath
if ($LASTEXITCODE -ne 0) { throw "wix build failed with code $LASTEXITCODE" }
if (-not (Test-Path $msiPath)) { throw "The MSI was not generated." }

$msi = Get-Item $msiPath
Write-Host ""
Write-Host ("MSI generated: {0} ({1:N2} MB)" -f $msi.FullName, ($msi.Length / 1MB))
