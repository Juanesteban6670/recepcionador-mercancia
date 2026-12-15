$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'No se encontró el compilador de .NET Framework 4.x.' }
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -Path $dist -ItemType Directory -Force | Out-Null
$exe = Join-Path $dist 'Recepcionador.exe'
$wpf = Join-Path $framework 'WPF'
$source = Join-Path $PSScriptRoot 'Recepcionador.cs'
$argsCsc = @(
    '/nologo', '/codepage:65001', '/target:winexe', '/platform:anycpu',
    ('/out:' + $exe),
    ('/reference:' + (Join-Path $wpf 'UIAutomationClient.dll')),
    ('/reference:' + (Join-Path $wpf 'UIAutomationTypes.dll')),
    ('/reference:' + (Join-Path $wpf 'WindowsBase.dll')),
    '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
    '/reference:Accessibility.dll', $source, (Join-Path $PSScriptRoot 'Recepcionador.Recepcion.cs')
)
& $csc @argsCsc
if ($LASTEXITCODE -ne 0) { throw 'Falló la compilación.' }
$selfTest = Start-Process -FilePath $exe -ArgumentList '--autoprueba' -WindowStyle Hidden -PassThru -Wait
if ($selfTest.ExitCode -ne 0) { throw 'Falló la autoprueba de seriales.' }
Write-Output 'Compilación y autopruebas correctas.'
