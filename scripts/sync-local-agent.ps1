param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$Source,
    [string]$Destination = (Join-Path $PSScriptRoot "..\artifacts\local-agent\gaia-local-agent.exe")
)

$resolvedDestination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$destinationDirectory = Split-Path -Parent $resolvedDestination

if (-not (Test-Path -LiteralPath $Source)) {
    throw "Local agent executable was not found at '$Source'. Build it in gaia-framework with 'yarn workspace @gaia-framework/local-agent-app sea:build'."
}

New-Item -ItemType Directory -Force -Path $destinationDirectory | Out-Null
Copy-Item -LiteralPath $Source -Destination $resolvedDestination -Force
Write-Host "Copied local agent executable to $resolvedDestination"
