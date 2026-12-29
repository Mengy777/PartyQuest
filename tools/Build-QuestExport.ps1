param(
    [Parameter(Mandatory = $true)][string] $UnityPath,
    [int] $VersionCode = 15,
    [string] $BaseApk = 'Builds/PartyQuest.apk'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Unity-Environment.ps1')
$env:PYTHONDONTWRITEBYTECODE = '1'
$unity = (Resolve-Path -LiteralPath $UnityPath).Path
$android = Join-Path (Split-Path -Parent $unity) 'Data/PlaybackEngines/AndroidPlayer'
$logs = Join-Path $PartyQuestRoot '.cache/logs'
$work = if ($env:PARTYQUEST_BUILD_WORK) { [System.IO.Path]::GetFullPath($env:PARTYQUEST_BUILD_WORK) } else { Join-Path $PartyQuestRoot '.cache' }
New-Item -ItemType Directory -Force $work | Out-Null
$env:PARTYQUEST_BUILD_WORK = $work
$export = Join-Path $work 'android-export-current'
$output = Join-Path $work 'pack-current/PartyQuest.apk'
Push-Location $PartyQuestRoot
try {
    & python -B tools/Validate-GameMap.py
    if ($LASTEXITCODE -ne 0) { throw 'Map validation failed.' }
    & python -B tools/Validate-CharacterData.py
    if ($LASTEXITCODE -ne 0) { throw 'Character validation failed.' }
    if (-not (Test-Path -LiteralPath 'Assets/LocalGame/Resources/PartyQuestMap/LocalLights.json' -PathType Leaf)) {
        throw 'Local lighting data is missing. Run tools/Export-LocalLighting.py with the local game data first.'
    }
    foreach ($required in @('roster.txt', 'playermale.bytes')) {
        if (-not (Test-Path -LiteralPath "Assets/LocalGame/Resources/PartyQuestCharacters/$required" -PathType Leaf)) {
            throw 'Character data is missing. Run tools/Export-Characters.py with the local game data first.'
        }
    }
    if (-not (Test-Path -LiteralPath $BaseApk -PathType Leaf)) { throw 'The compatible APK shell is missing.' }
    $arguments = @('-batchmode','-nographics','-quit','-buildTarget','Android',
        '-projectPath', ('"' + $PartyQuestRoot + '"'),
        '-logFile', ('"' + "$logs/export-current.log" + '"'),
        '-upmLogFile', ('"' + "$logs/upm-export-current.log" + '"'),
        '-giCustomCacheLocation', ('"' + "$PartyQuestRoot/.cache/gi" + '"'),
        '-executeMethod','PartyQuest.Editor.ProjectSetup.ExportQuestProject')
    $process = Start-Process -FilePath $unity -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $process.WaitForExit()
    if ($process.ExitCode -ne 0 -or -not (Select-String -Path "$logs/export-current.log" -Pattern 'Quest Android project exported to' -Quiet)) {
        throw "Unity export failed. See $logs/export-current.log"
    }
    & ./tools/Compile-QuestExport.ps1 -ExportPath $export -UnityPath $unity *> "$logs/il2cpp-current.log"
    if ($LASTEXITCODE -ne 0) { throw "IL2CPP failed. See $logs/il2cpp-current.log" }
    & python -B tools/Pack-QuestExport.py --base $BaseApk --export $export `
        --work (Join-Path $work 'pack-current') --output $output `
        --sdk "$android/SDK/build-tools/36.0.0" --java "$android/OpenJDK/bin/java.exe" `
        --keystore .cache/android-user/debug.keystore `
        --strip "$android/NDK/toolchains/llvm/prebuilt/windows-x86_64/bin/llvm-strip.exe" `
        --version PartyQuest --code $VersionCode *> "$logs/pack-current.log"
    if ($LASTEXITCODE -ne 0) { throw "APK packaging failed. See $logs/pack-current.log" }
    $canonical = Join-Path $PartyQuestRoot 'Builds/PartyQuest.apk'
    Copy-Item -LiteralPath $output -Destination $canonical -Force
    if (Test-Path -LiteralPath "$output.idsig") {
        Copy-Item -LiteralPath "$output.idsig" -Destination "$canonical.idsig" -Force
    }
    Write-Output "APK: $canonical"
} finally { Pop-Location }
