# JDK 17, Android SDK platform 35 and Build Tools 36.0.0.
param([switch]$DebugSign, [switch]$Test, [switch]$Offline)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$homeDir = $env:ANDROID_HOME
if (!$homeDir) { $homeDir = $env:ANDROID_SDK_ROOT }
if (!$homeDir) { throw 'Set ANDROID_HOME to your Android SDK directory.' }
$tools = Join-Path $homeDir 'build-tools\36.0.0'
$platform = Join-Path $homeDir 'platforms\android-35\android.jar'
if ($env:ANDROID_PLATFORM_JAR) { $platform = $env:ANDROID_PLATFORM_JAR }
if (!(Test-Path -LiteralPath $platform)) { throw "Missing SDK platform: $platform" }
function Invoke-Checked([string]$Tool, [string[]]$Arguments) {
    & $Tool @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Tool failed with exit code $LASTEXITCODE" }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$work = Join-Path $PSScriptRoot 'work'
$stage = Join-Path $work ([guid]::NewGuid().ToString('N'))
foreach ($dir in @("$stage\classes", "$stage\dex", "$work\tmp", "$work\android-home", 'outputs')) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}
$env:TEMP = "$work\tmp"
$env:TMP = $env:TEMP
$env:ANDROID_USER_HOME = "$work\android-home"
Invoke-Checked "$tools\aapt2.exe" @('compile','--dir','res','-o',"$stage\res.zip")
Invoke-Checked "$tools\aapt2.exe" @('link','-I',$platform,'--manifest','src\AndroidManifest.xml','-o',"$stage\base.apk","$stage\res.zip")
$sources = Get-ChildItem -LiteralPath 'src\java' -Filter '*.java' -Recurse | ForEach-Object FullName
Invoke-Checked 'javac' (@('-encoding','UTF-8','--release','8','-classpath',$platform,'-d',"$stage\classes") + $sources)
Invoke-Checked 'jar' @('cf',"$stage\app.jar",'-C',"$stage\classes",'.')
Invoke-Checked "$tools\d8.bat" @('--lib',$platform,'--min-api','26','--output',"$stage\dex","$stage\app.jar")
Copy-Item -LiteralPath "$stage\base.apk" -Destination "$stage\unsigned.apk"
$zip = [IO.Compression.ZipFile]::Open("$stage\unsigned.apk",'Update')
try {
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$stage\dex\classes.dex",'classes.dex') | Out-Null
} finally { $zip.Dispose() }
$out = 'outputs\interlude-unsigned.apk'
Invoke-Checked "$tools\zipalign.exe" @('-f','4',"$stage\unsigned.apk",$out)
if ($DebugSign) {
    # Standard Android debug credentials. Never use this local debug key for distribution.
    $key = "$work\debug.keystore"
    if (!(Test-Path -LiteralPath $key)) {
        Invoke-Checked 'keytool' @('-genkeypair','-keystore',$key,'-storetype','PKCS12','-alias','androiddebugkey','-storepass','android','-keypass','android','-keyalg','RSA','-keysize','2048','-validity','3650','-dname','CN=Android Debug')
    }
    $signed = 'outputs\interlude-debug.apk'
    Invoke-Checked "$tools\apksigner.bat" @('sign','--v4-signing-enabled','false','--ks',$key,'--ks-pass','pass:android','--out',$signed,$out)
    Invoke-Checked "$tools\apksigner.bat" @('verify','--verbose',$signed)
    $out = $signed
}
Invoke-Checked "$tools\zipalign.exe" @('-c','4',$out)
Get-FileHash -LiteralPath $out -Algorithm SHA256 | Format-List
if ($Test) { & "$PSScriptRoot\tests\check.ps1" -Stage $stage -Platform $platform -Offline:$Offline }
