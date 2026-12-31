param(
    [string] $LoginFile,
    [Parameter(Mandatory)][string] $EvidenceDirectory,
    [string] $Api = 'http://127.0.0.1:3001/api/v1',
    [string] $EntryId,
    [switch] $Insights,
    [switch] $ReviewSetup,
    [switch] $SyntheticInsightActivation,
    [switch] $SyntheticContext,
    [switch] $SyntheticConversation,
    [switch] $LiveConversation,
    [switch] $LiveContext,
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
    [switch] $ConfirmTestReminder,
    [string] $VoiceModel,
    [ValidateSet("client", "responses")]
    [string] $VoiceToolHandling,
    [switch] $VoiceRoom,
    [switch] $RecoverRoom,
    [ValidateSet("Question", "StreamingCaptions", "PrepareRelease", "CheckRelease", "SetupFailure", "FreshRoom")]
    [string] $VoiceScenario = "Question"
)
$ErrorActionPreference = 'Stop'
if ($VoiceModel -and (-not $Insights -or $LiveActivityVoice -or ($PSBoundParameters.Keys | Where-Object { $_ -match '^RoundTrip' }) -or $ReviewSetup -or $MarkReviewed)) {
    throw 'Run -VoiceModel separately with -Insights on a disposable owner.'
}
if (-not $VoiceModel -and $VoiceScenario -ne 'Question') { throw 'Supply -VoiceModel for a voice scenario.' }
if ($VoiceRoom -and (-not $VoiceModel -or $VoiceScenario -eq 'SetupFailure')) { throw 'Supply a managed Live model for -VoiceRoom.' }
if ($RecoverRoom -and -not $VoiceRoom) { throw 'Use -RecoverRoom with -VoiceRoom.' }
if ($VoiceScenario -eq 'FreshRoom' -and -not $VoiceRoom) { throw 'Use -VoiceScenario FreshRoom with -VoiceRoom.' }
$env:GAIA_VOICE_TEST_ROOM = if ($VoiceRoom) { 'true' } else { 'false' }
$env:GAIA_VOICE_RECOVER_ROOM = if ($RecoverRoom) { 'true' } else { 'false' }
$env:GAIA_VOICE_TEST_MODEL = $VoiceModel
$env:GAIA_VOICE_TEST_HANDLING = $VoiceToolHandling
$env:GAIA_VOICE_TEST_SCENARIO = $VoiceScenario
if ($RoundTripActivity -and (-not $Insights -or ($PSBoundParameters.Keys | Where-Object { $_ -match '^RoundTrip' -and $_ -ne 'RoundTripActivity' }) -or $ReviewSetup -or $MarkReviewed)) {
    throw 'Run -RoundTripActivity separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_ACTIVITY = if ($RoundTripActivity) { 'true' } else { 'false' }
if ($LiveActivityVoice -and (-not $Insights -or ($PSBoundParameters.Keys | Where-Object { $_ -match '^RoundTrip' }) -or $ReviewSetup -or $MarkReviewed)) {
    throw 'Run -LiveActivityVoice separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_ACTIVITY_VOICE = if ($LiveActivityVoice) { 'true' } else { 'false' }
if ($RoundTripHorizon -and (-not $Insights -or $ReviewSetup -or $MarkReviewed -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripReliability -or $RoundTripRanking -or $RoundTripTiming -or $RoundTripContinuity -or $RoundTripSituations)) {
    throw 'Use -RoundTripHorizon separately with -Insights on a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_HORIZON = if ($RoundTripHorizon) { 'true' } else { 'false' }
if ($ReviewSetup -and (-not $Insights -or $MarkReviewed -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripReliability -or $RoundTripRanking -or $RoundTripTiming -or $RoundTripContinuity -or $RoundTripSituations)) {
    throw 'Use -ReviewSetup separately with -Insights on a disposable owner with Insights off.'
}
$env:GAIA_INSIGHTS_SMOKE_SETUP = if ($ReviewSetup) { 'true' } else { 'false' }
if ($LiveConversation -and (-not $LoginFile -or $SyntheticContext -or $SyntheticInsightActivation -or $Insights -or $SyntheticConversation)) {
    throw 'Use -LiveConversation with a disposable loopback login.'
}
$env:GAIA_LIVE_CONVERSATION = if ($LiveConversation) { 'true' } else { 'false' }
if ($SyntheticConversation -and ($LoginFile -or $SyntheticContext -or $SyntheticInsightActivation -or $Insights)) {
    throw 'Run -SyntheticConversation alone without a login.'
}
$env:GAIA_CONVERSATION_SMOKE = if ($SyntheticConversation) { 'true' } else { 'false' }
if ($SyntheticContext -and ($Insights -or $LoginFile -or $SyntheticInsightActivation)) { throw 'Run -SyntheticContext alone without a login.' }
if ($LiveContext -and (-not $Insights -or -not $LoginFile -or $VoiceModel -or $LiveActivityVoice -or $MarkReviewed -or $ReviewSetup -or ($PSBoundParameters.Keys | Where-Object { $_ -match '^RoundTrip' }))) {
    throw 'Use -LiveContext separately with -Insights and a disposable login.'
}
$env:GAIA_CONTEXT_SMOKE = if ($SyntheticContext) { 'true' } elseif ($LiveContext) { 'live' } else { 'false' }
if ($SyntheticInsightActivation -and ($Insights -or $LoginFile)) { throw 'Run the synthetic notification check separately without a login.' }
if (-not $SyntheticConversation -and -not $SyntheticInsightActivation -and -not $SyntheticContext -and -not $LoginFile) { throw 'Supply a disposable login file.' }
$env:GAIA_INSIGHTS_SMOKE_ACTIVATION = if ($SyntheticInsightActivation) { 'true' } else { 'false' }
if (($RoundTripReliability -or $RoundTripRanking) -and (-not $Insights -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripContinuity -or $MarkReviewed -or ($RoundTripRanking -and $RoundTripReliability))) {
    throw 'Use -RoundTripReliability or -RoundTripRanking separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_RELIABILITY = if ($RoundTripReliability) { 'true' } else { 'false' }
$env:GAIA_INSIGHTS_SMOKE_RANKING = if ($RoundTripRanking) { 'true' } else { 'false' }
if ($RoundTripTiming -and (-not $Insights -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripContinuity -or $MarkReviewed -or $RoundTripRanking -or $RoundTripReliability)) {
    throw 'Use -RoundTripTiming separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_TIMING = if ($RoundTripTiming) { 'true' } else { 'false' }
if ($RoundTripContinuity -and (-not $Insights -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $MarkReviewed)) {
    throw 'Use -RoundTripContinuity separately with -Insights and a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_CONTINUITY = if ($RoundTripContinuity) { 'true' } else { 'false' }
if ($RoundTripSituations -and (-not $Insights -or $RoundTripDateQuestions -or $RoundTripInsightControls -or $RoundTripContinuity -or $MarkReviewed -or $RoundTripRanking -or $RoundTripTiming -or $RoundTripReliability)) {
    throw 'Use -RoundTripSituations separately with -Insights on a disposable owner.'
}
$env:GAIA_INSIGHTS_SMOKE_SITUATIONS = if ($RoundTripSituations) { 'true' } else { 'false' }
if ($RoundTripQuestions -and -not $RoundTripSituations) { throw 'Use -RoundTripQuestions with -Insights -RoundTripSituations.' }
$env:GAIA_INSIGHTS_SMOKE_QUESTIONS = if ($RoundTripQuestions) { 'true' } else { 'false' }
if (-not ([Uri]$Api).IsLoopback) { throw 'Use a disposable loopback server.' }
if ($MarkReviewed -and -not $Insights) { throw 'Use -MarkReviewed only with -Insights.' }
if ($RoundTripDateQuestions -and -not $Insights) { throw 'Use -RoundTripDateQuestions only with -Insights.' }
if ($ConfirmTestReminder -and -not $RoundTripInsightControls) { throw 'Use -ConfirmTestReminder only with -RoundTripInsightControls.' }
if ($RoundTripInsightControls -and (-not $Insights -or $RoundTripDateQuestions -or $MarkReviewed)) {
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
if ($VoiceRoom) {
    # The acceptance build has a private output directory. Keep the production bridge unchanged.
    $asset = Join-Path $output 'VoiceAudio/index.html'
    $page = Get-Content -LiteralPath "$root/src/GaiaDesktop.WinUI/Assets/VoiceAudio/index.html" -Raw
    if (-not $page.Contains('<script src="audio.js">')) { throw 'Unexpected audio bridge.' }
    Copy-Item -LiteralPath "$PSScriptRoot/RoomDevice.js" -Destination (Join-Path $output 'VoiceAudio/RoomDevice.js')
    $page.Replace('<script src="audio.js">', '<script src="RoomDevice.js"></script><script src="audio.js">') |
        Set-Content -LiteralPath $asset -Encoding utf8
}
try {
    $p = Start-Process -FilePath $exe -WorkingDirectory $output -WindowStyle Hidden -PassThru
    if (-not $p.WaitForExit(180000)) { $p.Kill(); throw 'Local identity acceptance did not finish.' }
}
finally {
    if ($VoiceRoom) {
        Copy-Item -LiteralPath "$root/src/GaiaDesktop.WinUI/Assets/VoiceAudio/index.html" -Destination $asset
        Remove-Item -LiteralPath (Join-Path $output 'VoiceAudio/RoomDevice.js')
    }
}
Get-Content (Join-Path $env:GAIA_IDENTITY_CAPTURE_DIR 'receipt.txt') -Tail 12
exit $p.ExitCode
