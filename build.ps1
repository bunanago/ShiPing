[CmdletBinding()]
param([switch]$Test, [switch]$Screens, [switch]$Package, [switch]$VideoTest, [switch]$LoopbackTest)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
. .\build\Refs.ps1
New-Item -ItemType Directory -Path out -Force | Out-Null
function Invoke-ShiPingCompiler([string[]]$Options) {
    & $compiler @cscOptions @Options
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
}
Invoke-ShiPingCompiler @('/target:exe','/out:out\MakeIcon.exe','build\MakeIcon.cs')
& .\out\MakeIcon.exe 'out\ShiPing.ico'
if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed.' }
$sources = @(Get-ChildItem -LiteralPath src -File -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$files = @('/win32manifest:src\App.manifest','/win32icon:out\ShiPing.ico','/resource:out\ShiPing.ico,ShiPing.ico')
foreach ($layout in Get-ChildItem -LiteralPath src -Filter '*.xaml') {
    $files += '/resource:' + $layout.FullName + ',' + $layout.Name
}
$files += $sources
Invoke-ShiPingCompiler (@('/target:winexe','/out:out\ShiPing.exe','/main:ShiPing.Startup') + $files)
Write-Host 'Built out\ShiPing.exe'
if ($Test -or $Screens -or $VideoTest -or $LoopbackTest) {
    $specs = @(Get-ChildItem -LiteralPath tests -File -Filter '*.cs' | ForEach-Object { $_.FullName })
    Invoke-ShiPingCompiler (@('/target:exe','/out:out\ShiPing.Tests.exe','/main:ShiPing.TestSuite','/define:TESTS') + $files + $specs)
    $argsList = @()
    if ($Screens) { $argsList += '--screens' }
    if ($VideoTest) { $argsList += '--video' }
    if ($LoopbackTest) { $argsList += '--loopback' }
    & .\out\ShiPing.Tests.exe @argsList
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
if ($Package) { & .\build\Package.ps1 }
