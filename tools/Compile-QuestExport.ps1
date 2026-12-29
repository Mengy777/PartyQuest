param(
    [Parameter(Mandatory = $true)][string] $ExportPath,
    [Parameter(Mandatory = $true)][string] $UnityPath
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Unity-Environment.ps1')
$export = (Resolve-Path -LiteralPath $ExportPath).Path.Replace('\','/')
$editor = Split-Path -Parent (Resolve-Path -LiteralPath $UnityPath).Path
$android = (Join-Path $editor 'Data/PlaybackEngines/AndroidPlayer').Replace('\','/')
$ndk = "$android/NDK"
$sdk = "$android/SDK"
$library = "$export/unityLibrary"
$work = if ($env:PARTYQUEST_BUILD_WORK) { $env:PARTYQUEST_BUILD_WORK } else { Join-Path $PartyQuestRoot '.cache' }
$cache = (Join-Path $work 'il2cpp-export').Replace('\','/')
New-Item -ItemType Directory -Force $cache | Out-Null
$env:ANDROID_SDK_ROOT=$sdk
$env:ANDROID_NDK_ROOT=$ndk
$env:NDK_ROOT=$ndk
$env:ANDROID_NDK_HOME=$ndk
$exe = "$library/src/main/Il2CppOutputProject/IL2CPP/build/deploy/il2cpp.exe"
$arguments = @(
    '--compile-cpp','--platform=Android','--architecture=arm64',
    "--outputpath=$library/src/main/jniLibs/arm64-v8a/libil2cpp.so",
    "--baselib-directory=$library/src/main/jniStaticLibs/arm64-v8a",
    '--incremental-g-c-time-slice=3','--configuration=Release','--dotnetprofile=unityaot-linux',
    "--usymtool-path=$library/src/main/Il2CppOutputProject/usymtool.exe",
    "--profiler-output-file=$cache/il2cpp_conv.traceevents",'--static-lib-il2-cpp',
    "--data-folder=$library/src/main/Il2CppOutputProject/Source/il2cppOutput/data",
    "--generatedcppdir=$library/src/main/Il2CppOutputProject/Source/il2cppOutput",
    "--cachedirectory=$cache/cache","--tool-chain-path=$ndk"
)
& $exe @arguments
if ($LASTEXITCODE -ne 0) { throw "IL2CPP compilation failed with exit code $LASTEXITCODE" }
