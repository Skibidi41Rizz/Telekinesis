# Flat Thunderstore package for Telekinesis: DLL at the zip root next to
# manifest.json / icon.png / README.md / CHANGELOG.md, like other BRUTALISTICK VR packages.
param (
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression.FileSystem | Out-Null

$ProjectDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
Set-Location $ProjectDir

$manifest = Get-Content (Join-Path $ProjectDir "manifest.json") -Raw | ConvertFrom-Json
$version = $manifest.version_number
$zipName = "$($manifest.name)-$version.zip"
$zipPath = Join-Path $ProjectDir $zipName

Write-Host "=== 1. Building $($manifest.name) $version ($Configuration) ===" -ForegroundColor Cyan
dotnet build -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

$dll = Join-Path $ProjectDir "bin\$Configuration\Telekinesis.dll"
if (-not (Test-Path $dll)) { throw "Missing $dll" }

Write-Host "=== 2. Staging flat package ===" -ForegroundColor Cyan
$staging = Join-Path $ProjectDir "ThunderstoreStaging"
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging | Out-Null

Copy-Item $dll (Join-Path $staging "Telekinesis.dll")
foreach ($f in "manifest.json", "icon.png", "README.md", "CHANGELOG.md") {
    $src = Join-Path $ProjectDir $f
    if (-not (Test-Path $src)) { throw "Missing required package file: $f" }
    Copy-Item $src (Join-Path $staging $f)
}

Write-Host "=== 3. Zipping $zipName ===" -ForegroundColor Cyan
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($staging, $zipPath, "Optimal", $false)

Write-Host "=== 4. Checking the package ===" -ForegroundColor Cyan
$zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
$names = @($zip.Entries | ForEach-Object { $_.FullName })
foreach ($e in $zip.Entries) { Write-Host ("  {0}  [{1} bytes]" -f $e.FullName, $e.Length) }

$problems = @()
foreach ($required in "manifest.json", "icon.png", "README.md", "Telekinesis.dll") {
    if ($names -notcontains $required) { $problems += "missing $required at zip root" }
}
foreach ($n in $names) {
    if ($n.Contains("\") -or $n.Contains("/")) { $problems += "nested entry: $n" }
}

Add-Type -AssemblyName System.Drawing
$iconEntry = $zip.Entries | Where-Object { $_.FullName -eq "icon.png" }
$iconTmp = Join-Path $env:TEMP "tk_icon_check.png"
[System.IO.File]::WriteAllBytes($iconTmp, ($iconEntry | ForEach-Object { $s = $_.Open(); $ms = New-Object System.IO.MemoryStream; $s.CopyTo($ms); $s.Dispose(); $ms.ToArray() }))
$img = [System.Drawing.Image]::FromFile($iconTmp)
if ($img.Width -ne 256 -or $img.Height -ne 256) { $problems += "icon is $($img.Width)x$($img.Height), must be 256x256" }
$img.Dispose(); Remove-Item $iconTmp -Force

$zip.Dispose()
Remove-Item $staging -Recurse -Force

if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host "  PROBLEM: $_" -ForegroundColor Red }
    throw "Package is not valid"
}

Write-Host ""
Write-Host "OK: $zipPath" -ForegroundColor Green
Write-Host "Upload this file to Thunderstore -> Upload -> Telekinesis" -ForegroundColor Green
