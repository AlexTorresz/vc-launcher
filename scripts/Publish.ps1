param(
    [string] $Output = 'dist',
    [switch] $FrameworkDependent
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
$stage = $null
try {
    $privateSdk = Join-Path $root '.sdk'
    $privateDotnet = Join-Path $privateSdk 'dotnet.exe'
    $dotnet = if (Test-Path -LiteralPath $privateDotnet) {
        $env:DOTNET_CLI_HOME = $privateSdk
        $privateDotnet
    } else { 'dotnet' }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $target = [System.IO.Path]::GetFullPath($Output, $root)
    $tempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
    $stage = Join-Path $tempRoot ('gtavi-publish-' + [guid]::NewGuid().ToString('N'))
    $contained = (!$FrameworkDependent).ToString().ToLowerInvariant()
    $applications = [ordered]@{ 'Launcher.Desktop' = 'GTA VI Launcher.exe'; 'Launcher.Direct' = 'GTA VI.exe' }
    foreach ($app in $applications.Keys) {
        & $dotnet publish "src/$app/$app.csproj" -c Release -r win-x64 --self-contained $contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o (Join-Path $stage $app)
        if ($LASTEXITCODE -ne 0) { throw "Falha ao publicar $app." }
    }
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    foreach ($app in $applications.Keys) {
        Copy-Item -LiteralPath (Join-Path (Join-Path $stage $app) $applications[$app]) -Destination $target -Force
    }
    foreach ($folder in @('assets/backgrounds', 'assets/icons', 'assets/profiles', 'config')) {
        New-Item -ItemType Directory -Force -Path (Join-Path $target $folder) | Out-Null
    }
    Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination $target -Force
    Write-Output $target
} finally {
    if ($stage -and (Test-Path -LiteralPath $stage -PathType Container)) {
        $resolved = (Resolve-Path -LiteralPath $stage).ProviderPath
        if ($resolved.StartsWith($tempRoot, [System.StringComparison]::OrdinalIgnoreCase) -and
            (Split-Path $resolved -Leaf) -match '^gtavi-publish-[0-9a-f]{32}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
    Pop-Location
}
