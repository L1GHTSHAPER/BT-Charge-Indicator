# Contributing

For missing readings please use the [device report](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/issues/new?template=device_support.yml). See the [compatibility table](docs/COMPATIBILITY.md) before opening a duplicate.

## Build from source

Requirements:

- Windows 10 or Windows 11;
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) at the exact version in [global.json](global.json).

Create a self-contained single-file build:

```powershell
.\build.ps1
```

The executable will be created at `dist\BTChargeIndicator.exe`.

Create a smaller framework-dependent build:

```powershell
.\build.ps1 -Portable
```

## Testing

Run these commands from the repository root on Windows with the pinned SDK.

```powershell
dotnet build BTChargeIndicator.csproj -c Release
dotnet run --project Tests/BTChargeIndicator.ProtocolTests.csproj -c Release
```

The test runner exercises WinRT queries and native menus as well as isolated protocol parsers, settings, history and localization. Run in an interactive Windows session. Hardware checks are separate. Record the [manual scenarios](docs/HARDWARE.md) you verified and which devices you used.

For UI changes check English and Russian labels and both themes. Keep device identifiers and real measurement files out of commits and screenshots.

## Prepare a release

Update Version and FileVersion in BTChargeIndicator.csproj and add a matching CHANGELOG.md entry. Run the tests, then run the packaging check locally.

```powershell
.\build.ps1
.\tools\prepare-release.ps1
```

The Windows workflow builds the executable, checks its file version and prepares the changelog excerpt and SHA-256 file. Pushing a matching version tag such as `v1.11.0` creates a GitHub release draft. Review the attached executable, checksum and release notes before publishing.

## WinGet packaging

Download BTChargeIndicator.exe from the published GitHub release into dist/. Use the published asset so that the hash matches the file WinGet downloads. With PowerShell 7, run the following from the repository root.

```powershell
$manifest = ./tools/prepare-winget.ps1 -Executable ./dist/BTChargeIndicator.exe
winget validate --manifest $manifest
```

Submit only the resulting version directory under manifests/l/L1GHTSHAPER/BTChargeIndicator in a separate pull request to microsoft/winget-pkgs.
