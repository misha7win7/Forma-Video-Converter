$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
$program = Join-Path $env:TEMP ("FormaQA-" + [Guid]::NewGuid().ToString("N") + ".exe")
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x64 /target:exe "/out:$program" /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\Components.cs src\Engine.cs tests\Run.cs
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed" }
    & $program
    if ($LASTEXITCODE -ne 0) { throw "Test failed" }
} finally {
    if (Test-Path -LiteralPath $program) { Remove-Item -LiteralPath $program }
    Pop-Location
}
