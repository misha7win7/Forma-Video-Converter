param([string]$Output, [switch]$Portable)
if (!$Output) {
    $Output = if ($Portable) { 'Forma Video Converter Portable.exe' } else { 'Forma Video Converter.exe' }
}
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$iconTool = Join-Path $env:TEMP ("FormaIcon-" + [Guid]::NewGuid().ToString("N") + ".exe")
try {
    $shared = @('/nologo','/codepage:65001','/platform:x64','/optimize+',"/lib:$framework\WPF",'/r:PresentationCore.dll','/r:PresentationFramework.dll','/r:WindowsBase.dll','/r:System.Xaml.dll')
    & $compiler @shared /target:exe /define:ICON "/out:$iconTool" src\Art.cs
    if ($LASTEXITCODE -ne 0) { throw 'Icon compilation failed' }
    & $iconTool src\Forma.ico
    if ($LASTEXITCODE -ne 0) { throw 'Icon creation failed' }
    if ($Portable) { $shared += '/define:PORTABLE' }
    & $compiler @shared /target:winexe "/out:$Output" /win32icon:src\Forma.ico /resource:src\Main.xaml,Main.xaml /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\*.cs
    if ($LASTEXITCODE -ne 0) { throw 'Application compilation failed' }
    Get-Item -LiteralPath $Output | Select-Object Name, Length, LastWriteTime
} finally {
    if (Test-Path -LiteralPath $iconTool) { Remove-Item -LiteralPath $iconTool }
    Pop-Location
}
