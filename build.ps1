# Gera AppOtimizador.exe com o compilador que ja vem no Windows.
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = Join-Path $PSScriptRoot 'src'
$exe = Join-Path $PSScriptRoot 'AppOtimizador.exe'
$ico = Join-Path $src 'app.ico'

function Invoke-Build([string[]]$extra) {
    $a = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/out:$exe", "/lib:$fw\WPF",
        '/r:PresentationFramework.dll', '/r:PresentationCore.dll', '/r:WindowsBase.dll', "/r:$fw\System.Xaml.dll", "/r:$fw\System.Web.Extensions.dll",
        "/resource:$src\Shell.xaml,Shell.xaml", "/win32manifest:$src\app.manifest") + $extra + (Get-ChildItem $src -Filter *.cs | ForEach-Object FullName)
    & "$fw\csc.exe" $a
    if ($LASTEXITCODE -ne 0) { throw 'A compilacao falhou.' }
}

if (-not (Test-Path $ico)) {
    # O icone e desenhado pelo proprio app.
    Invoke-Build @()
    Start-Process $exe -ArgumentList '--icon', "`"$ico`"" -Wait
}
Invoke-Build @("/win32icon:$ico")

"Pronto: $exe"
