param([string]$Destination="dist")
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
    $portable = Join-Path $dest 'Forma Video Converter Portable'
    $zip = Join-Path $dest 'Forma-Video-Converter-Portable-win-x64.zip'
    $standalone = Join-Path $dest 'Forma-Video-Converter.exe'
    if ((Test-Path -LiteralPath $portable) -or (Test-Path -LiteralPath $zip) -or (Test-Path -LiteralPath $standalone)) {
        throw 'Use -Destination with a fresh folder. Existing portable copies may contain personal files.'
    }
    $tools = Join-Path $portable 'tools'
    $licenses = Join-Path $portable 'licenses'
    foreach ($path in @($tools,$licenses,"$portable\Data","$portable\Output")) {
        [IO.Directory]::CreateDirectory($path) | Out-Null
    }
    & .\src\Build.ps1 -Output $standalone
    & .\src\Build.ps1 -Output "$portable\Forma Video Converter Portable.exe" -Portable
    $expected = @{
        'deno.exe'='428008EA031E5DE664A50D321E1F628BDE45D6D40D333E861868B1AF412340B2'
        'ffmpeg.exe'='ED8F66CB877087A96F5BBB40A2944F0E764F2AD8870D5CB647360D912E62BC07'
        'ffprobe.exe'='DF0199F606FAA88E9AD192732A7C3987ACFB647663534C297772E17730611A08'
        'yt-dlp.exe'='4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6'
        'LICENSE'='8CEB4B9EE5ADEDDE47B31E975C1D90C73AD27B6B165A1DCD80C7C545EB65B903'
    }
    $cached = Join-Path $env:LOCALAPPDATA 'FormaVideo\tools'
    $ready = $true
    foreach ($file in $expected.Keys) {
        $path = Join-Path $cached $file
        if (!(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path).Hash -ne $expected[$file]) { $ready=$false; break }
    }
    if ($ready) {
        foreach ($file in $expected.Keys) { Copy-Item -LiteralPath (Join-Path $cached $file) -Destination $tools }
    } else {
        $prep = Join-Path $portable 'Prepare.exe'
        & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x64 /target:exe /define:PORTABLE,PREPARE "/out:$prep" /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\Components.cs src\Engine.cs
        if ($LASTEXITCODE -ne 0) { throw 'Preparation build failed' }
        & $prep
        if ($LASTEXITCODE -ne 0) { throw 'Component preparation failed' }
        Remove-Item -LiteralPath $prep
    }
    foreach ($file in $expected.Keys) {
        if ((Get-FileHash -LiteralPath (Join-Path $tools $file)).Hash -ne $expected[$file]) { throw "Unexpected file: $file" }
    }
    Move-Item -LiteralPath "$tools\LICENSE" -Destination "$licenses\FFmpeg-LICENSE.txt"
    $notices = @{
        'Deno-LICENSE.txt'=@('denoland/deno/v2.9.10/LICENSE.md','F62497FFFECC0852960C8D3E6934B9DB86D16396E9B604072E923892CAE3A588')
        'yt-dlp-LICENSE.txt'=@('yt-dlp/yt-dlp/2026.12.12/LICENSE','7E12E5DF4BAE12CB21581BA157CED20E1986A0508DD10D0E8A4AB9A4CF94E85C')
        'yt-dlp-THIRD-PARTY.txt'=@('yt-dlp/yt-dlp/2026.12.12/THIRD_PARTY_LICENSES.txt','510233B06AB5222B087D3384AC82EE3F369FDE9991FB71E08175D88B72383584')
    }
    foreach ($file in $notices.Keys) {
        $output = Join-Path $licenses $file
        if (Test-Path -LiteralPath "src\notices\$file") { Copy-Item -LiteralPath "src\notices\$file" -Destination $output }
        else { Invoke-WebRequest -UseBasicParsing -Uri ('https://raw.githubusercontent.com/' + $notices[$file][0]) -OutFile $output }
        if ((Get-FileHash -LiteralPath $output).Hash -ne $notices[$file][1]) { throw "Unexpected notice: $file" }
    }
    [IO.File]::WriteAllText("$portable\Readme.txt",[IO.File]::ReadAllText((Resolve-Path 'src\Portable.txt').Path),[Text.UTF8Encoding]::new($true))
    [IO.Compression.ZipFile]::CreateFromDirectory($portable,$zip,[IO.Compression.CompressionLevel]::Optimal,$true)
    Get-FileHash -LiteralPath $zip,$standalone | Format-List
} finally {
    Pop-Location
}
