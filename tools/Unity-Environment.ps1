# Dot-source before launching Unity for this project.
$PartyQuestRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$cacheRoot = Join-Path $PartyQuestRoot '.cache'
$paths = @('tmp','upm','asset-store','gradle','android-user','windows-local','windows-roaming','xdg','logs','gi')
foreach ($name in $paths) {
    [System.IO.Directory]::CreateDirectory((Join-Path $cacheRoot $name)) | Out-Null
}
$gradleProperties = Join-Path $cacheRoot 'gradle\gradle.properties'
if (-not (Test-Path -LiteralPath $gradleProperties)) {
    [System.IO.File]::WriteAllText($gradleProperties, "org.gradle.daemon=false`norg.gradle.workers.max=4`n")
}
$env:TEMP = Join-Path $cacheRoot 'tmp'
$env:TMP = $env:TEMP
$env:UPM_CACHE_ROOT = Join-Path $cacheRoot 'upm'
$env:ASSETSTORE_CACHE_PATH = Join-Path $cacheRoot 'asset-store'
$env:GRADLE_USER_HOME = Join-Path $cacheRoot 'gradle'
$env:ANDROID_USER_HOME = Join-Path $cacheRoot 'android-user'
Remove-Item Env:ANDROID_SDK_HOME -ErrorAction SilentlyContinue
Remove-Item Env:ANDROID_PREFS_ROOT -ErrorAction SilentlyContinue
$env:XDG_CACHE_HOME = Join-Path $cacheRoot 'xdg'
$env:LOCALAPPDATA = Join-Path $cacheRoot 'windows-local'
$env:APPDATA = Join-Path $cacheRoot 'windows-roaming'
