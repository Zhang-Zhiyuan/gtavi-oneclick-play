param(
    [Parameter(Mandatory)][string]$KeroseneSource,
    [string]$OutputDirectory = $PSScriptRoot,
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$sourceDir = (Resolve-Path -LiteralPath $KeroseneSource).Path
$revision = git -C $sourceDir rev-parse HEAD
if ($LASTEXITCODE -or $revision -ne 'b7c889337af42b31fd467815cd65faa8f42b17cd') { throw 'Use the Kerosene v0.14.5-alpha source checkout.' }
git -C $sourceDir diff --quiet HEAD -- include/kerosene_addon.h sdk/vicehook
if ($LASTEXITCODE) { throw 'The SDK checkout differs from the pinned source.' }
if ((g++ -dumpmachine) -ne 'x86_64-w64-mingw32') { throw 'Use a Windows x86-64 MinGW-w64 compiler.' }
$build = [IO.Directory]::CreateTempSubdirectory('gtavi-addon-build-')
try {
    if ($Test) {
        $testDir = Join-Path $PSScriptRoot '../tests/trainer'
        foreach ($testName in 'quick-tools-test','quick-weapons-test','vehicles-test','sprint-test','aim-test') {
            $testExe = Join-Path $build.FullName "$testName.exe"
            g++ -std=c++17 -O2 -finput-charset=UTF-8 -fexec-charset=UTF-8 "-I$testDir" "-I$sourceDir/include" "-I$sourceDir/sdk/vicehook/inc" (Join-Path $testDir "$testName.cpp") -o $testExe
            if ($LASTEXITCODE) { throw "Could not compile $testName." }
            & $testExe
            if ($LASTEXITCODE) { throw "$testName failed." }
        }
    }
    $lib = Join-Path $build.FullName 'libViceHook.a'
    dlltool -m i386:x86-64 -d (Join-Path $sourceDir 'sdk/vicehook/ViceHook.def') -l $lib
    if ($LASTEXITCODE) { throw 'Could not build the ViceHook SDK import library.' }
    $addon = Join-Path $build.FullName 'OneClickQuickTools.asi'
    g++ -std=c++17 -O2 -s -shared -static -fno-exceptions -fno-rtti -finput-charset=UTF-8 -fexec-charset=UTF-8 '-Wl,--no-insert-timestamp,--image-base,0x180000000' "-I$sourceDir/include" "-I$sourceDir/sdk/vicehook/inc" (Join-Path $PSScriptRoot 'quick-tools.cpp') $lib -o $addon
    if ($LASTEXITCODE) { throw 'Could not compile the addon.' }
    [IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
    Copy-Item -LiteralPath $addon -Destination (Join-Path $OutputDirectory 'OneClickQuickTools.asi') -Force
    (Get-FileHash -LiteralPath $addon).Hash.ToLowerInvariant()
} finally {
    foreach ($file in $build.EnumerateFiles()) { $file.Delete() }
    $build.Delete()
}
