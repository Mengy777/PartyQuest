# Optional local installation when Unity Package Manager stalls.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Unity-Environment.ps1')
$packages = @(
    @{ Name='com.unity.inputsystem'; Version='1.14.2'; Sha='be6c4fd0abf5b9b45f956b97294032a67f3c2f4d' },
    @{ Name='com.unity.xr.core-utils'; Version='2.3.0'; Sha='f4116c6290594e2609ede158fccdad4a54a17081' },
    @{ Name='com.unity.xr.legacyinputhelpers'; Version='2.1.11'; Sha='a3936666e06871a5fd0461a69a4d99efb31a21c1' },
    @{ Name='com.unity.xr.management'; Version='4.5.4'; Sha='e3a3882b360a930851150ee50076985f763c9b3f' },
    @{ Name='com.unity.xr.openxr'; Version='1.16.1'; Sha='ef0033a586bf33cb236bfe77cb661fe1b2882748' }
)
$downloads = Join-Path $cacheRoot 'unity-tarballs'
$staging = Join-Path $PartyQuestRoot '.tools\unity-packages'
[System.IO.Directory]::CreateDirectory($downloads) | Out-Null
[System.IO.Directory]::CreateDirectory($staging) | Out-Null
function Hide-EmbeddedPackageTests([string] $Root) {
    foreach ($name in @('Tests', 'DocCodeSamples.Tests')) {
        $path = Join-Path $Root $name
        if (Test-Path -LiteralPath $path) {
            Move-Item -LiteralPath $path -Destination ($path + '~')
            if (Test-Path -LiteralPath ($path + '.meta')) {
                Move-Item -LiteralPath ($path + '.meta') -Destination ($path + '~.meta')
            }
        }
    }
}
foreach ($package in $packages) {
    $destination = Join-Path $PartyQuestRoot ('Packages\' + $package.Name)
    if (Test-Path -LiteralPath (Join-Path $destination 'package.json')) {
        $installed = Get-Content -Raw -LiteralPath (Join-Path $destination 'package.json') | ConvertFrom-Json
        if ($installed.version -ne $package.Version) { throw "Unexpected version at $destination" }
        Hide-EmbeddedPackageTests $destination
        continue
    }
    if (Test-Path -LiteralPath $destination) { throw "Incomplete package directory at $destination" }
    $archive = Join-Path $downloads ($package.Name + '-' + $package.Version + '.tgz')
    if (-not (Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive -Algorithm SHA1).Hash -ne $package.Sha) {
        $url = 'https://download.packages.unity.com/{0}/-/{0}-{1}.tgz' -f $package.Name, $package.Version
        Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing -TimeoutSec 300
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA1).Hash -ne $package.Sha) { throw "Checksum mismatch: $archive" }
    $unpack = Join-Path $staging $package.Name
    if (Test-Path -LiteralPath $unpack) { throw "Incomplete staging directory at $unpack" }
    [System.IO.Directory]::CreateDirectory($unpack) | Out-Null
    & tar.exe -xzf $archive -C $unpack --strip-components 1
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $unpack 'package.json'))) { throw "Extraction failed: $archive" }
    Hide-EmbeddedPackageTests $unpack
    Move-Item -LiteralPath $unpack -Destination $destination
    Write-Output "Installed $($package.Name) $($package.Version) locally."
}
