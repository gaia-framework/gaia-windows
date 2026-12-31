$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$build = Join-Path $repo 'src/GaiaDesktop.WinUI/bin/x64/Debug/net10.0-windows10.0.22621.0'
$target = [IO.Path]::GetFullPath((Join-Path $build 'AppX'))
$sourceManifest = [xml](Get-Content -LiteralPath (Join-Path $repo 'src/GaiaDesktop.WinUI/Package.appxmanifest') -Raw)
$packageName = "GaiaDesktop.WinUI_$($sourceManifest.Package.Identity.Version)_x64_Debug"
$package = Join-Path $repo "src/GaiaDesktop.WinUI/AppPackages/${packageName}_Test/$packageName.msix"
$registered = @(Get-AppxPackage -Name $sourceManifest.Package.Identity.Name | Where-Object {
    $_.Publisher -eq $sourceManifest.Package.Identity.Publisher -and
    $_.InstallLocation -and [IO.Path]::GetFullPath($_.InstallLocation) -eq $target
})
if ($registered.Count -ne 1) { throw 'Register this checkout with the manifest publisher before refreshing its layout.' }
$registeredManifestPath = Join-Path $target 'AppxManifest.xml'
$registeredManifestBytes = [IO.File]::ReadAllBytes($registeredManifestPath)
[xml]$registeredManifest = [IO.File]::ReadAllText($registeredManifestPath)
$hashes = @{}
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($name in @('GaiaDesktop.Shared.dll', 'GaiaDesktop.Services.dll', 'GaiaDesktop.WinUI.dll')) {
        $entry = $zip.GetEntry($name)
        if (-not $entry) { throw "Package is missing $name" }
        $stream = $entry.Open()
        try { $hashes[$name] = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) } finally { $stream.Dispose() }
        if ($hashes[$name] -ne (Get-FileHash -LiteralPath (Join-Path $build $name)).Hash) { throw "Package/build mismatch: $name" }
    }
    $reader = [IO.StreamReader]::new($zip.GetEntry('AppxManifest.xml').Open())
    try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
    if ($manifest.Package.Identity.Name -ne $registered[0].Name -or $manifest.Package.Identity.Publisher -ne $registered[0].Publisher) {
        throw 'Package identity changed.'
    }
    if ($manifest.Package.Dependencies.OuterXml -ne $registeredManifest.Package.Dependencies.OuterXml) {
        throw 'Runtime dependencies changed; refresh package registration before copying binaries.'
    }
} finally { $zip.Dispose() }
$canonicalProcesses = @(Get-Process GaiaDesktop.WinUI -ErrorAction SilentlyContinue | Where-Object {
    [IO.Path]::GetFullPath($_.Path) -eq (Join-Path $target 'GaiaDesktop.WinUI.exe')
})
$canonicalProcesses | ForEach-Object {
    Stop-Process -Id $_.Id
    $_.WaitForExit(10000) | Out-Null
}
[IO.Compression.ZipFile]::ExtractToDirectory($package, $target, $true)
# Keep the registered development version/runtime manifest; a source build may have a lower
# shipping version than the locally registered acceptance package. Do not rewrite registration.
[IO.File]::WriteAllBytes($registeredManifestPath, $registeredManifestBytes)
foreach ($name in $hashes.Keys) {
    if ($hashes[$name] -ne (Get-FileHash -LiteralPath (Join-Path $target $name)).Hash) { throw "AppX hash mismatch: $name" }
    Write-Output "$name verified $($hashes[$name])"
}
Write-Output 'Complete package refreshed; account LocalState and package registration preserved.'
