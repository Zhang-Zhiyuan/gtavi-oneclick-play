param([string]$SourceDirectory, [string]$Destination = (Join-Path $PSScriptRoot '../artifacts/bundles'))
$ErrorActionPreference = 'Stop'
[IO.Directory]::CreateDirectory($Destination) | Out-Null
$community = [xml](Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'community-dlssg.props'))
$partFolder = Join-Path $Destination 'community-dlssg'
function Test-Part($part) {
    $path = Join-Path $partFolder $part.Include
    [IO.File]::Exists($path) -and (Get-FileHash -LiteralPath $path).Hash -eq $part.Expected
}
$neededArchives = @($community.Project.ItemGroup.CommunityArchive | Where-Object {
    $source = $_.Include
    $community.Project.ItemGroup.CommunityPart | Where-Object { $_.Archive -eq $source -and !(Test-Part $_) } | Select-Object -First 1
})
$larp = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'stable.json') | ConvertFrom-Json
$vodka = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'vodka.json') | ConvertFrom-Json
$trainer = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'kerosene.json') | ConvertFrom-Json
$trainerFile = "Kerosene-$($trainer.Version)-larp.zip"
if ($larp.Count -ne 2 -or @($larp | Where-Object { $_.Preview -or $_.Tag -notmatch '^v\d+\.\d+\.\d+$' }).Count -or
    $vodka.Preview -or $vodka.Tag -notmatch '^v\d+\.\d+\.\d+$') { throw 'Only stable engine packages may be bundled.' }
$pins = @(
    foreach ($item in $larp) {
        [PSCustomObject]@{ Asset=$item.Asset; Sha256=$item.Sha256; Bytes=$item.Bytes; Url="https://git.larpcity.xyz/larpcity/larp/releases/download/$($item.Tag)/$($item.Asset)" }
    }
    [PSCustomObject]@{ Asset="vodka-$($vodka.Tag)-win64.zip"; Original=$vodka.Name; Sha256=$vodka.Sha256; Bytes=$vodka.Bytes; Url="https://download.vodka.build/$($vodka.Tag)/$($vodka.Name)"; Mirror="https://git.vodka.build/skuza/vodka/releases/download/$($vodka.Tag)/$($vodka.Name)" }
    [PSCustomObject]@{ Asset=$trainerFile; Sha256=$trainer.Sha256; Bytes=$trainer.Bytes; Url="https://github.com/ACDevkit/Kerosene/releases/download/v$($trainer.Version)/$trainerFile" }
    $neededArchives
)
foreach ($item in $pins) {
    $target = Join-Path $Destination $item.Asset
    if ((Test-Path -LiteralPath $target) -and (Get-FileHash -LiteralPath $target).Hash -eq $item.Sha256) { continue }
    $part = $target + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        if ($SourceDirectory) {
            $from = Join-Path $SourceDirectory $item.Asset
            if ($item.Original -and !(Test-Path -LiteralPath $from)) { $from = Join-Path $SourceDirectory $item.Original }
            if (!(Test-Path -LiteralPath $from)) { $from = Join-Path $SourceDirectory ($item.Sha256 + '-' + $item.Asset) }
            Copy-Item -LiteralPath $from -Destination $part
        }
        elseif ($item.Mirror) {
            try { Invoke-WebRequest -Uri $item.Url -OutFile $part -MaximumRedirection 0 }
            catch {
                if ($_.Exception.Response.StatusCode -eq 451) { throw }
                try { Invoke-WebRequest -Uri $item.Mirror -OutFile $part -MaximumRedirection 0 }
                catch {
                    if ($_.Exception.Response.StatusCode -eq 451 -or $item.Sha256 -ne '8661734d7297ecf32f295c882f81f193d0ed5b208aa2a840608133d46a92fb3c') { throw }
                    # Historical snapshot only. Both byte count and SHA-256 remain mandatory below.
                    Invoke-WebRequest -Uri 'https://git.gtahub.st/github/git.vodka.build--skuza--vodka/releases/download/v0.9.2/vodka-win64.zip' -OutFile $part
                }
            }
        }
        else { Invoke-WebRequest -Uri $item.Url -OutFile $part }
        if (($item.Bytes -and (Get-Item -LiteralPath $part).Length -ne $item.Bytes) -or (Get-FileHash -LiteralPath $part).Hash -ne $item.Sha256) {
            throw "SHA-256 or size mismatch: $($item.Asset)"
        }
        Move-Item -LiteralPath $part -Destination $target -Force
    } finally { if ([IO.File]::Exists($part)) { [IO.File]::Delete($part) } }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
& (Join-Path $PSScriptRoot 'Pack.ps1') -Directory $Destination -Archives $larp.Asset
foreach ($source in $neededArchives) {
    $zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $Destination $source.Asset))
    try {
        foreach ($part in $community.Project.ItemGroup.CommunityPart | Where-Object { $_.Archive -eq $source.Include }) {
            if (Test-Part $part) { continue }
            $target = Join-Path $partFolder $part.Include
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
            $temp = $target + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
            try {
                $entry = $zip.GetEntry($part.Member)
                if (!$entry) { throw "Missing community DLSS-G archive member: $($part.Member)" }
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $temp)
                if ((Get-FileHash -LiteralPath $temp).Hash -ne $part.Expected) { throw "Incorrect component: $($part.Member)" }
                Move-Item -LiteralPath $temp -Destination $target -Force
            } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
        }
    } finally { $zip.Dispose() }
}
