param(
    [string] $LoginFile,
    [Parameter(Mandatory)][string] $EvidenceDirectory,
    [string] $Api = 'http://127.0.0.1:3001/api/v1',
    [string] $EntryId,
    [switch] $Insights,
    [switch] $ReviewSetup,
    [switch] $SyntheticInsightActivation,
    [switch] $MarkReviewed,
    [switch] $RoundTripDateQuestions,
    [switch] $RoundTripInsightControls,
    [switch] $RoundTripReliability,
    [switch] $RoundTripRanking,
    [switch] $RoundTripTiming,
    [switch] $RoundTripContinuity,
    [switch] $RoundTripSituations,
    [switch] $RoundTripQuestions,
    [switch] $RoundTripHorizon,
    [switch] $RoundTripActivity,
    [switch] $LiveActivityVoice,
    [switch] $ConfirmTestReminder
)
$ErrorActionPreference = 'Stop'
if ($RoundTripActivity -and (!$Insights -or ($PSBoundParameters.Keys | Where-Object { $_ -match '^RoundTrip' -and $_ -ne 'RoundTripActivity' }) -or $ReviewSetup -or $MarkReviewed)) {
    throw 'Run -RoundTripActivity separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_ACTIVITY = if ($RoundTripActivity) { 'true' } else { 'false' }
if ($LiveActivityVoice -and (!$Insights -or ($PSBoundParameters.Keys | Where-Object { $_ -match '^RoundTrip' }) -or $ReviewSetup -or $MarkReviewed)) {
    throw 'Run -LiveActivityVoice separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_ACTIVITY_VOICE = if ($LiveActivityVoice) { 'true' } else { 'false' }
if ($RoundTripHorizon -and (!$Insights -or $ReviewSetup -or $MarkReviewed -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripReliability -or $RoundTripRanking -or $RoundTripTiming -or $RoundTripContinuity -or $RoundTripSituations)) {
    throw 'Use -RoundTripHorizon separately with -Insights on a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_HORIZON = if ($RoundTripHorizon) { 'true' } else { 'false' }
if ($ReviewSetup -and (!$Insights -or $MarkReviewed -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripReliability -or $RoundTripRanking -or $RoundTripTiming -or $RoundTripContinuity -or $RoundTripSituations)) {
    throw 'Use -ReviewSetup separately with -Insights on a disposable owner with Insights off.'
}
$env:GAIA_INSIGHTS_SMOKE_SETUP = if ($ReviewSetup) { 'true' } else { 'false' }
if ($SyntheticInsightActivation -and ($Insights -or $LoginFile)) { throw 'Run the synthetic notification check separately without a login.' }
if (!$SyntheticInsightActivation -and !$LoginFile) { throw 'Supply a disposable login file.' }
$env:GAIA_INSIGHTS_SMOKE_ACTIVATION = if ($SyntheticInsightActivation) { 'true' } else { 'false' }
if (($RoundTripReliability -or $RoundTripRanking) -and (!$Insights -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripContinuity -or $MarkReviewed -or ($RoundTripRanking -and $RoundTripReliability))) {
    throw 'Use -RoundTripReliability or -RoundTripRanking separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_RELIABILITY = if ($RoundTripReliability) { 'true' } else { 'false' }
$env:GAIA_INSIGHTS_SMOKE_RANKING = if ($RoundTripRanking) { 'true' } else { 'false' }
if ($RoundTripTiming -and (!$Insights -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripContinuity -or $MarkReviewed -or $RoundTripRanking -or $RoundTripReliability)) {
    throw 'Use -RoundTripTiming separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_TIMING = if ($RoundTripTiming) { 'true' } else { 'false' }
if ($RoundTripContinuity -and (!$Insights -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $MarkReviewed)) {
    throw 'Use -RoundTripContinuity separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_CONTINUITY = if ($RoundTripContinuity) { 'true' } else { 'false' }
if ($RoundTripSituations -and (!$Insights -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripContinuity -or $MarkReviewed -or $RoundTripRanking -or $RoundTripTiming -or $RoundTripReliability)) {
    throw 'Use -RoundTripSituations separately with -Insights on a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_SITUATIONS = if ($RoundTripSituations) { 'true' } else { 'false' }
if ($RoundTripQuestions -and !$RoundTripSituations) { throw 'Use -RoundTripQuestions with -Insights -RoundTripSituations.' }
$env:GAIA_INSIGHTS_SMOKE_QUESTIONS = if ($RoundTripQuestions) { 'true' } else { 'false' }
if (-not ([Uri]$Api).IsLoopback) { throw 'Use a disposable loopback server.' }
if ($MarkReviewed -and !$Insights) { throw 'Use -MarkReviewed only with -Insights.' }
if ($RoundTripDateQuestions -and !$Insights) { throw 'Use -RoundTripDateQuestions only with -Insights.' }
if ($ConfirmTestReminder -and !$RoundTripInsightControls) { throw 'Use -ConfirmTestReminder only with -RoundTripInsightControls.' }
if ($RoundTripInsightControls -and (!$Insights -or $RoundTripDateQuestions -or $MarkReviewed)) {
    throw 'Run -RoundTripInsightControls separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_CONTROLS = if ($RoundTripInsightControls) { 'true' } else { 'false' }
$env:GAIA_INSIGHTS_SMOKE_CONFIRM = if ($ConfirmTestReminder) { 'true' } else { 'false' }
$env:GAIA_INSIGHTS_SMOKE = if ($Insights) { 'true' } else { 'false' }
$env:GAIA_INSIGHTS_SMOKE_REVIEW = if ($MarkReviewed) { 'true' } else { 'false' }
$env:GAIA_INSIGHTS_SMOKE_DATES = if ($RoundTripDateQuestions) { 'true' } else { 'false' }
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$tests = (Resolve-Path "$PSScriptRoot/IdentityAcceptance.targets").Path
$env:GAIA_IDENTITY_TEST_API = $Api
$env:GAIA_IDENTITY_EXPECTED_ENTRY = $EntryId
$env:GAIA_IDENTITY_TEST_LOGIN = if ($LoginFile) { (Resolve-Path -LiteralPath $LoginFile).Path }
$env:GAIA_IDENTITY_CAPTURE_DIR = (New-Item -ItemType Directory -Path $EvidenceDirectory -Force).FullName
$output = Join-Path $root 'src/GaiaDesktop.WinUI/bin/x64/IdentityAcceptance/net10.0-windows10.0.22621.0/win-x64'
dotnet build "$root/src/GaiaDesktop.WinUI/GaiaDesktop.WinUI.csproj" -c IdentityAcceptance -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:WindowsPackageType=None -p:AppxPackageSigningEnabled=false -p:PublishReadyToRun=false "-p:CustomAfterMicrosoftCommonTargets=$tests" -warnaserror --verbosity quiet
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$exe = Join-Path $output 'GaiaDesktop.WinUI.exe'
$p = Start-Process -FilePath $exe -WorkingDirectory $output -WindowStyle Hidden -PassThru
if (-not $p.WaitForExit(180000)) { $p.Kill(); throw 'Local identity acceptance did not finish.' }
Get-Content (Join-Path $env:GAIA_IDENTITY_CAPTURE_DIR 'receipt.txt') -Tail 12
exit $p.ExitCode
