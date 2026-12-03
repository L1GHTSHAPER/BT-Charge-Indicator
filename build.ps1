param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Portable
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $localDotnet = if ($env:LOCALAPPDATA) { Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
    $systemDotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
    $dotnetPath = $null

    foreach ($candidate in @($localDotnet, $systemDotnet)) {
        if ($candidate -and (Test-Path $candidate)) {
            $resolvedSdk = & $candidate --version 2>$null
            if ($LASTEXITCODE -eq 0 -and $resolvedSdk -eq (Get-Content global.json -Raw | ConvertFrom-Json).sdk.version) {
                $dotnetPath = $candidate
                break
            }
        }
    }

    if (-not $dotnetPath) {
        throw 'Install the .NET 10 SDK pinned in global.json. Install it from https://dotnet.microsoft.com/download/dotnet/10.0'
    }

    $arguments = @(
        'publish',
        (Join-Path $PSScriptRoot 'BTChargeIndicator.csproj'),
        '--configuration', $Configuration,
        '--runtime', 'win-x64',
        '--output', (Join-Path $PSScriptRoot 'dist'),
        '-p:PublishSingleFile=true'
    )

    if ($Portable) {
        $arguments += '--no-self-contained'
    } else {
        $arguments += '--self-contained'
        $arguments += '-p:IncludeNativeLibrariesForSelfExtract=true'
        $arguments += '-p:EnableCompressionInSingleFile=true'
    }

    & $dotnetPath @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Build failed with exit code $LASTEXITCODE."
    }

    Write-Host "Ready: $(Join-Path $PSScriptRoot 'dist\BTChargeIndicator.exe')"
} finally {
    Pop-Location
}
