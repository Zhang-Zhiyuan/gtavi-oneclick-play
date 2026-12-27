param([string]$BundleDirectory = (Join-Path $PSScriptRoot '../artifacts/bundles'))
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = [xml](Get-Content -Raw -LiteralPath "$root/LarpManager.csproj")
$community = [xml](Get-Content -Raw -LiteralPath "$PSScriptRoot/community-dlssg.props")
$larp = Get-Content -Raw -LiteralPath "$PSScriptRoot/stable.json" | ConvertFrom-Json
$vodka = Get-Content -Raw -LiteralPath "$PSScriptRoot/vodka.json" | ConvertFrom-Json
$trainer = Get-Content -Raw -LiteralPath "$PSScriptRoot/kerosene.json" | ConvertFrom-Json

# Use the same archives as the build. Never collect notices from a player's
# installation, where filenames and contents can be customized.
function Read-PackageNotices([string]$name, [string]$archive, [string]$expected, [string[]]$required) {
    $path = Join-Path $BundleDirectory $archive
    if ((Get-FileHash -LiteralPath $path).Hash -ne $expected) { throw "Unexpected archive: $archive" }
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        $notices = @($zip.Entries | Where-Object {
            $_.Name -and $_.FullName -match '^(Larp/(LICENSE|THIRD-PARTY)\.txt|Larp/(bin/[^/]+|licenses)/(LICENSE|THIRD-PARTY-NOTICE)-[^/]+\.(txt|md)|LICENSE|licenses/.*\.(txt|md))$'
        })
        foreach ($file in $required) {
            if ($file -notin $notices.FullName) { throw "Missing notice in $archive - $file" }
        }
        foreach ($entry in $notices) {
            $reader = [IO.StreamReader]::new($entry.Open())
            try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            if ([string]::IsNullOrWhiteSpace($text)) { throw "Empty notice: $($entry.FullName)" }
            "$name  $($entry.FullName)"
            $text.TrimEnd()
            ''
        }
    } finally { $zip.Dispose() }
}

"GTAVI One-Click Play $($project.Project.PropertyGroup.Version)"
'Source code for the bundled engines accompanies this release. The game itself is not included.'
''
foreach ($file in 'LICENSE', 'THIRD-PARTY-NOTICES.txt', 'trainer/NOTICE.txt') {
    $file
    (Get-Content -Raw -LiteralPath (Join-Path $root $file)).TrimEnd()
    ''
}
foreach ($engine in $larp) {
    Read-PackageNotices "LarpCity $($engine.Tag)  $($engine.Asset)" $engine.Asset $engine.Sha256 @('Larp/LICENSE.txt', 'Larp/THIRD-PARTY.txt')
}
Read-PackageNotices "VODKA $($vodka.Tag)" "vodka-$($vodka.Tag)-win64.zip" $vodka.Sha256 @('LICENSE')
Read-PackageNotices "Kerosene $($trainer.Version)" "Kerosene-$($trainer.Version)-larp.zip" $trainer.Sha256 @(
    'licenses/Kerosene-LICENSE.txt', 'licenses/ViceHook-LICENSE.txt', 'licenses/ViceHook-NOTICE.md', 'licenses/THIRD-PARTY.txt'
)
foreach ($part in $community.Project.ItemGroup.CommunityPart) {
    if ($part.Include -notmatch '\.(txt|md)$') { continue }
    $file = Join-Path "$BundleDirectory/community-dlssg" $part.Include
    if ((Get-FileHash -LiteralPath $file).Hash -ne $part.Expected) { throw "Unexpected notice: $($part.Include)" }
    $source = $community.Project.ItemGroup.CommunityArchive | Where-Object Include -eq $part.Archive
    "Community DLSS frame generation  $($source.Asset)  $($part.Include)"
    (Get-Content -Raw -LiteralPath $file).TrimEnd()
    ''
}
