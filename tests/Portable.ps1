param([string]$Archive="dist\Forma-Video-Converter-Portable-win-x64.zip")
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
$base = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$id = 'Forma-Portable-QA-' + [Guid]::NewGuid().ToString('N')
$temp = Join-Path $base $id
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Archive).Path,$temp)
    $portable = Join-Path $temp 'Forma Video Converter Portable'
    $program = Join-Path $portable 'Tests.exe'
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    & "$framework\csc.exe" /nologo /codepage:65001 /platform:x64 /target:exe /define:PORTABLE "/out:$program" /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\Components.cs src\Engine.cs tests\Run.cs
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
    & $program seed
    if ($LASTEXITCODE -ne 0) { throw 'First run failed' }
    $moved = Join-Path $temp 'USB Test'
    if ((Resolve-Path -LiteralPath $portable).Path -ne "$base\$id\Forma Video Converter Portable" -or $moved -ne "$base\$id\USB Test") { throw 'Unexpected test path' }
    Rename-Item -LiteralPath $portable -NewName 'USB Test'
    & "$moved\Tests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Portable test failed' }
} finally {
    if ((Test-Path -LiteralPath $temp) -and (Resolve-Path -LiteralPath $temp).Path -eq "$base\$id" -and $id -match '^Forma-Portable-QA-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
    Pop-Location
}
