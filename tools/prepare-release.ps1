param([string]$Tag)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dist = Join-Path $root 'dist'
$exe = Get-Item -LiteralPath (Join-Path $dist 'BTChargeIndicator.exe')
$project = [xml](Get-Content -LiteralPath (Join-Path $root 'BTChargeIndicator.csproj') -Raw)
$version = $project.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$' -or ($Tag -and $Tag -cne "v$version")) {
    throw "Expected tag v$version, received $Tag."
}
if ($exe.VersionInfo.FileVersion -ne "$version.0") {
    throw "Executable version $($exe.VersionInfo.FileVersion) does not match $version."
}

$log = Get-Content -LiteralPath (Join-Path $root 'CHANGELOG.md') -Raw -Encoding utf8
$pattern = '(?ms)^## ' + [regex]::Escape($version) + ' - [^\r\n]+\r?\n(?<notes>.*?)(?=^## |\z)'
$notes = [regex]::Match($log, $pattern).Groups['notes'].Value.Trim()
if (!$notes) { throw "Missing changelog for $version." }

$hash = (Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $($exe.Name)" | Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
@"
$notes

### Windows 10/11 x64

Download **BTChargeIndicator.exe**. The .NET runtime is included. Exit the previous tray app before launching this copy.

Скачайте **BTChargeIndicator.exe**. Установка не требуется. Перед запуском закройте предыдущую версию через меню в трее.

SHA-256 ``$hash``
"@ | Set-Content -LiteralPath (Join-Path $dist 'release-notes.md') -Encoding utf8
