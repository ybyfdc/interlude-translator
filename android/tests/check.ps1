# Invoked by build.ps1 -Test from the Android project root.
param([string]$Stage, [string]$Platform, [switch]$Offline)
$ErrorActionPreference = 'Stop'
$lib = "$Stage\testlib"
$classes = "$Stage\test-classes"
New-Item -ItemType Directory -Path "$classes\com\android\tools" -Force | Out-Null
$opts = @('-B','-q','-f','tests\pom.xml','org.apache.maven.plugins:maven-dependency-plugin:3.8.1:copy-dependencies',"-DoutputDirectory=$lib")
if ($Offline) { $opts = @('-o') + $opts }
Invoke-Checked 'mvn.cmd' $opts
foreach ($aar in Get-ChildItem -LiteralPath $lib -Filter '*.aar') {
    $archive = [IO.Compression.ZipFile]::OpenRead($aar.FullName)
    try {
        $entry = $archive.GetEntry('classes.jar')
        if ($entry) { [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,"$lib\$($aar.BaseName).jar") }
    } finally { $archive.Dispose() }
}
$json = Get-ChildItem -LiteralPath $lib -Filter 'android-json-*.jar'
if ($json.Count -ne 1 -or $json.DirectoryName -ne $lib) { throw 'Unexpected JSON dependency' }
Move-Item -LiteralPath $json.FullName -Destination "$Stage\json.jar"
$androidLibs = "$lib\*"
$base = "work/$(Split-Path $Stage -Leaf)/base.apk"
@"
android_merged_manifest=src/AndroidManifest.xml
android_resource_apk=$base
android_custom_package=cn.mujianyi.mobile
android_merged_resources=res
"@ | Set-Content "$classes\com\android\tools\test_config.properties" -Encoding ASCII
$files = Get-ChildItem -LiteralPath 'tests' -Filter '*Checks.java' | ForEach-Object FullName
Invoke-Checked 'javac' (@('-encoding','UTF-8','-cp',"$Platform;$Stage\classes;$lib\*",'-d',$classes) + $files)
$cp = "$classes;$Stage\classes"
Invoke-Checked 'java' @('-Dfile.encoding=UTF-8','-cp',"$cp;$Stage\json.jar;$lib\*",'org.junit.runner.JUnitCore','cn.mujianyi.mobile.StreamChecks')
Invoke-Checked 'java' @('-Drobolectric.offline=true',"-Drobolectric.dependency.dir=$lib",'-Dfile.encoding=UTF-8','-cp',"$cp;$androidLibs",'org.junit.runner.JUnitCore','cn.mujianyi.mobile.AndroidChecks','cn.mujianyi.mobile.SelectionChecks','cn.mujianyi.mobile.BubbleChecks','cn.mujianyi.mobile.CaptureChecks')
