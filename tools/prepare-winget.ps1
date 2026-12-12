param(
    [string]$Executable = (Join-Path $PSScriptRoot '../dist/BTChargeIndicator.exe'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../dist/winget')
)

$ErrorActionPreference = 'Stop'
$exe = Get-Item -LiteralPath $Executable
$version = ($exe.VersionInfo.ProductVersion -split '[+]')[0]
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $exe.VersionInfo.FileVersion -ne "$version.0" -or
    $exe.VersionInfo.OriginalFilename -ne 'BTChargeIndicator.dll') { throw 'Unexpected executable metadata.' }
$sha = (Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash
$id = 'L1GHTSHAPER.BTChargeIndicator'
$repo = 'https://github.com/L1GHTSHAPER/BT-Charge-Indicator'
$dir = Join-Path $OutputDirectory "manifests/l/L1GHTSHAPER/BTChargeIndicator/$version"
$dir = (New-Item -ItemType Directory -Path $dir -Force).FullName
$schema = '1.28.0'
function Write-PackageManifest([string]$suffix, [string]$kind, [string]$fields) {
    $yaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$kind.$schema.schema.json

PackageIdentifier: $id
PackageVersion: $version
$fields
ManifestType: $kind
ManifestVersion: $schema
"@
    [IO.File]::WriteAllText((Join-Path $dir "$id$suffix.yaml"), $yaml.TrimEnd() + "`n", [Text.UTF8Encoding]::new($false))
}

Write-PackageManifest '' 'version' 'DefaultLocale: en-US'
Write-PackageManifest '.installer' 'installer' @"
InstallerType: portable
MinimumOSVersion: 10.0.19041.0
Commands:
- BTChargeIndicator
Installers:
- Architecture: x64
  InstallerUrl: $repo/releases/download/v$version/BTChargeIndicator.exe
  InstallerSha256: $sha
"@
Write-PackageManifest '.locale.en-US' 'defaultLocale' @"
PackageLocale: en-US
Publisher: L1GHTSHAPER
PublisherUrl: https://github.com/L1GHTSHAPER
PublisherSupportUrl: $repo/issues
PackageName: BT Charge Indicator
PackageUrl: $repo
License: MIT
LicenseUrl: $repo/blob/v$version/LICENSE
ShortDescription: Monitor Bluetooth device battery levels in the Windows system tray.
Tags:
- battery
- bluetooth
- earbuds
- headphones
- system-tray
ReleaseNotesUrl: $repo/releases/tag/v$version
"@
Write-PackageManifest '.locale.ru-RU' 'locale' @"
PackageLocale: ru-RU
Publisher: L1GHTSHAPER
PackageName: BT Charge Indicator
License: MIT
ShortDescription: Показывает заряд Bluetooth-устройств в области уведомлений Windows.
ReleaseNotesUrl: $repo/releases/tag/v$version
"@
Write-Output $dir
