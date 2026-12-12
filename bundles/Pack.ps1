param([Parameter(Mandatory)][string]$Directory, [Parameter(Mandatory)][string[]]$Archives)
$ErrorActionPreference = 'Stop'
# Keep the original ZIP bytes, including local headers and central directory.
# Large compressed members (DLSS, FSR, etc.) can be identical across all four ZIPs.
$offsets = @{}
$index = [ordered]@{}
$path = Join-Path $Directory 'larp.bin'
$temp = $path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
$hash = [Security.Cryptography.SHA256]::Create()
try {
    $out = [IO.File]::Open($temp, 'CreateNew', 'Write', 'None')
    try {
        foreach ($name in $Archives) {
            $bytes = [IO.File]::ReadAllBytes((Join-Path $Directory $name))
            $raw = [IO.MemoryStream]::new($bytes, $false)
            $zip = [IO.Compression.ZipArchive]::new($raw, 'Read')
            try {
                $cuts = @(0, $bytes.Length)
                foreach ($entry in $zip.Entries) {
                    if ($entry.CompressedLength -lt 64KB) { continue }
                    # Opening a member positions the archive stream at its compressed payload.
                    $entry.Open().Dispose()
                    $cuts += $raw.Position, ($raw.Position + $entry.CompressedLength)
                }
            } finally { $zip.Dispose() }
            $index[$name] = @()
            $start = 0
            foreach ($end in ($cuts | Sort-Object -Unique)) {
                if ($end -eq $start) { continue }
                $length = $end - $start
                $key = [Convert]::ToBase64String($hash.ComputeHash($bytes, $start, $length))
                if (!$offsets.ContainsKey($key)) {
                    $offsets[$key] = $out.Position
                    $out.Write($bytes, $start, $length)
                }
                $index[$name] += ,@($offsets[$key], $length)
                $start = $end
            }
        }
    } finally { $out.Dispose() }
    $map = ConvertTo-Json -InputObject $index -Depth 5 -Compress
    [IO.File]::WriteAllText((Join-Path $Directory 'larp-index.json'), $map)
    Move-Item -LiteralPath $temp -Destination $path -Force
} finally {
    $hash.Dispose()
    if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
}
