[CmdletBinding()]
param(
    [string] $OpenApiDocument,
    [string] $PackagePath
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = Split-Path $PSScriptRoot
if ($OpenApiDocument) { $OpenApiDocument = (Resolve-Path -LiteralPath $OpenApiDocument).Path }
$work = [IO.Directory]::CreateTempSubdirectory('gaia-sdk-smoke-')
try {
    $feed = Join-Path $work 'feed'
    if ($PackagePath) {
        $package = Get-Item -LiteralPath $PackagePath -ErrorAction Stop
        New-Item -ItemType Directory -Path $feed | Out-Null
        Copy-Item -LiteralPath $package.FullName -Destination $feed
    } else {
        $localVersion = "0.0.0-local.$([Guid]::NewGuid().ToString('N'))"
        dotnet pack "$repo/src/Gaia.Sdk/Gaia.Sdk.csproj" -c Release -p:Version=$localVersion -o $feed
        $package = Get-Item -LiteralPath (Join-Path $feed "Gaia.Sdk.$localVersion.nupkg")
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $desktopLibraries = $archive.Entries | Where-Object FullName -Like '*/GaiaDesktop*.dll'
        if ($desktopLibraries) { throw 'The standalone SDK contains a desktop assembly.' }
        $reader = [IO.StreamReader]::new($archive.GetEntry('Gaia.Sdk.nuspec').Open())
        try { [xml]$metadata = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $version = [string]$metadata.package.metadata.version
        if ($metadata.package.metadata.id -cne 'Gaia.Sdk' -or $package.Name -cne "Gaia.Sdk.$version.nupkg") {
            throw 'The NuGet package identity does not match the SDK release filename.'
        }
        if ($metadata.SelectNodes("//*[local-name()='dependency' and starts-with(@id,'GaiaDesktop')]").Count) {
            throw 'The standalone SDK requires a desktop package.'
        }
    } finally {
        $archive.Dispose()
    }
    $consumer = Join-Path $work 'Consumer'
    dotnet new console --framework net10.0 -o $consumer --no-restore
    Copy-Item "$PSScriptRoot/sdk-consumer.cs" "$consumer/Program.cs" -Force
    Copy-Item "$PSScriptRoot/sdk-contract-examples.cs" "$consumer/ContractExamples.cs"
    Push-Location $consumer
    try {
        dotnet add package Gaia.Sdk --version $version --no-restore
        @'
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="../feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Gaia.Sdk" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
'@ | Set-Content -LiteralPath NuGet.Config
        dotnet restore --configfile NuGet.Config --packages "$work/packages"
        $installedVersion = $version.ToLowerInvariant()
        $installed = Join-Path $work "packages/gaia.sdk/$installedVersion/gaia.sdk.$installedVersion.nupkg"
        if ((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $package.FullName).Hash) {
            throw 'The standalone app restored different package bytes.'
        }
        $arguments = if ($OpenApiDocument) { @("--", $OpenApiDocument) } else { @() }
        dotnet run -c Release --no-restore @arguments
    } finally {
        Pop-Location
    }
} finally {
    # Only the directory allocated for this smoke test contains the local feed and consumer.
    if ($work.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())) {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}
