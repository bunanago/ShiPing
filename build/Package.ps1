[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'dist'
$built = Join-Path $root 'out\ShiPing.exe'
$guide = Join-Path $root 'docs\QuickStart.txt'
$exe = Join-Path $outDir 'ShiPing.exe'
$archive = Join-Path $outDir 'ShiPing-Windows11.zip'
$manifest = Join-Path $outDir 'SHA256SUMS.txt'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
Copy-Item -LiteralPath $built -Destination $exe -Force
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
# An explicit allow-list prevents test fixtures and local user data from entering the release.
$temp = Join-Path $outDir ([Guid]::NewGuid().ToString('N') + '.tmp')
try {
    $zip = [System.IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $exe, 'ShiPing.exe') | Out-Null
        $entry = $zip.CreateEntry('QuickStart.txt')
        $writer = [IO.StreamWriter]::new($entry.Open(),[Text.UTF8Encoding]::new($true))
        try { $writer.Write([IO.File]::ReadAllText($guide).Replace("`r","").Replace("`n","`r`n")) }
        finally { $writer.Dispose() }
    }
    finally { $zip.Dispose() }
    Copy-Item -LiteralPath $temp -Destination $archive -Force
}
finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force } }
$check = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    if (($check.Entries.FullName -join '|') -ne 'ShiPing.exe|QuickStart.txt') { throw 'Invalid archive contents.' }
    $stream = $check.GetEntry('ShiPing.exe').Open()
    try { $innerHash = (Get-FileHash -Algorithm SHA256 -InputStream $stream).Hash }
    finally { $stream.Dispose() }
    if ($innerHash -ne (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash) { throw 'Archive verification failed.' }
}
finally { $check.Dispose() }
$sums = foreach ($file in @($exe, $archive)) {
    $hash = Get-FileHash -LiteralPath $file -Algorithm SHA256
    $hash.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($file)
}
[IO.File]::WriteAllLines($manifest,[string[]]$sums,[Text.Encoding]::ASCII)
Write-Host "Verified release files in $outDir"
$sums
