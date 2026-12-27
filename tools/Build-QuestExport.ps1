param(
    [Parameter(Mandatory = $true)][string] $UnityPath,
    [string] $Version = '1.3',
    [int] $VersionCode = 4,
    [string] $BaseApk = 'Builds/PartyQuest.apk'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Unity-Environment.ps1')
$env:PYTHONDONTWRITEBYTECODE = '1'
$unity = (Resolve-Path -LiteralPath $UnityPath).Path
$android = Join-Path (Split-Path -Parent $unity) 'Data/PlaybackEngines/AndroidPlayer'
$logs = Join-Path $PartyQuestRoot '.cache/logs'
$export = Join-Path $PartyQuestRoot ".cache/android-export-$Version"
$output = Join-Path $PartyQuestRoot "Builds/PartyQuest-$Version.apk"
Push-Location $PartyQuestRoot
try {
    & python -B tools/Validate-GameMap.py
    if ($LASTEXITCODE -ne 0) { throw 'Map validation failed.' }
    if (-not (Test-Path -LiteralPath $BaseApk -PathType Leaf)) { throw 'The compatible APK shell is missing.' }
    $arguments = @('-batchmode','-nographics','-quit','-buildTarget','Android',
        '-projectPath', ('"' + $PartyQuestRoot + '"'),
        '-logFile', ('"' + "$logs/export-$Version.log" + '"'),
        '-upmLogFile', ('"' + "$logs/upm-export-$Version.log" + '"'),
        '-giCustomCacheLocation', ('"' + "$PartyQuestRoot/.cache/gi" + '"'),
        '-executeMethod','PartyQuest.Editor.ProjectSetup.ExportQuestProject')
    $process = Start-Process -FilePath $unity -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $process.WaitForExit()
    if ($process.ExitCode -ne 0 -or -not (Select-String -Path "$logs/export-$Version.log" -Pattern 'Quest Android project exported to' -Quiet)) {
        throw "Unity export failed. See $logs/export-$Version.log"
    }
    & ./tools/Compile-QuestExport.ps1 -ExportPath $export -UnityPath $unity *> "$logs/il2cpp-$Version.log"
    if ($LASTEXITCODE -ne 0) { throw "IL2CPP failed. See $logs/il2cpp-$Version.log" }
    & python -B tools/Pack-QuestExport.py --base $BaseApk --export $export `
        --work ".cache/pack-$Version" --output $output `
        --sdk "$android/SDK/build-tools/36.0.0" --java "$android/OpenJDK/bin/java.exe" `
        --keystore .cache/android-user/debug.keystore `
        --strip "$android/NDK/toolchains/llvm/prebuilt/windows-x86_64/bin/llvm-strip.exe" `
        --version $Version --code $VersionCode *> "$logs/pack-$Version.log"
    if ($LASTEXITCODE -ne 0) { throw "APK packaging failed. See $logs/pack-$Version.log" }
    Write-Output "APK: $output"
} finally { Pop-Location }
