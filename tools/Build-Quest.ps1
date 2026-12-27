param(
    [string] $UnityPath = '',
    [switch] $ConfigureOnly,
    [switch] $BuildOnly
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Unity-Environment.ps1')
if (-not $UnityPath) {
    $UnityPath = Join-Path $PartyQuestRoot '.tools\Unity\Editor\Unity.exe'
}
if (-not (Test-Path -LiteralPath $UnityPath -PathType Leaf)) {
    throw "Unity Editor not found: $UnityPath. Supply -UnityPath."
}
$logRoot = Join-Path $cacheRoot 'logs'
function Invoke-PartyQuestUnity([string] $Method, [string] $LogName) {
    $log = Join-Path $logRoot $LogName
    $upm = Join-Path $logRoot ('upm-' + $LogName)
    $arguments = @('-batchmode','-nographics','-quit','-buildTarget','Android',
        '-projectPath', ('"' + $PartyQuestRoot + '"'),
        '-logFile', ('"' + $log + '"'),
        '-upmLogFile', ('"' + $upm + '"'),
        '-giCustomCacheLocation', ('"' + (Join-Path $cacheRoot 'gi') + '"'),
        '-executeMethod', $Method)
    $process = Start-Process -FilePath $UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "Unity failed with exit code $($process.ExitCode). See $log"
    }
}
Push-Location $PartyQuestRoot
try {
    if (-not $BuildOnly) {
        Invoke-PartyQuestUnity 'PartyQuest.Editor.ProjectSetup.Configure' 'configure.log'
    }
    if (-not $ConfigureOnly) {
        Invoke-PartyQuestUnity 'PartyQuest.Editor.ProjectSetup.BuildQuest' 'build.log'
        Write-Output "APK: $(Join-Path $PartyQuestRoot 'Builds\PartyQuest.apk')"
    }
} finally { Pop-Location }
