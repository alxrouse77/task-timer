# Сборка Timer.exe на Windows 11 без Node.js и .NET SDK
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path $csc)) {
  throw "Не найден компилятор C# ($csc). Требуется Windows с .NET Framework 4.x."
}

$coreDll = Join-Path $root 'Microsoft.Web.WebView2.Core.dll'
$wfDll = Join-Path $root 'Microsoft.Web.WebView2.WinForms.dll'
$loaderDll = Join-Path $root 'WebView2Loader.dll'

if (-not ((Test-Path $coreDll) -and (Test-Path $wfDll) -and (Test-Path $loaderDll))) {
  Write-Host 'Загрузка официального пакета Microsoft.Web.WebView2 с nuget.org...'
  $tmpZip = Join-Path $env:TEMP 'webview2-build.zip'
  $tmpDir = Join-Path $env:TEMP 'webview2-build'
  if (Test-Path $tmpDir) { Remove-Item $tmpDir -Recurse -Force }

  [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
  Invoke-WebRequest -Uri 'https://www.nuget.org/api/v2/package/Microsoft.Web.WebView2' -OutFile $tmpZip -UseBasicParsing
  Expand-Archive -Path $tmpZip -DestinationPath $tmpDir -Force

  $netDir = Get-ChildItem (Join-Path $tmpDir 'lib') -Directory |
    Where-Object { $_.Name -match '^net4' } |
    Sort-Object Name -Descending |
    Select-Object -First 1

  Copy-Item (Join-Path $netDir.FullName 'Microsoft.Web.WebView2.Core.dll') $root -Force
  Copy-Item (Join-Path $netDir.FullName 'Microsoft.Web.WebView2.WinForms.dll') $root -Force
  Copy-Item (Join-Path $tmpDir 'runtimes\win-x64\native\WebView2Loader.dll') $root -Force

  Remove-Item $tmpZip -Force -ErrorAction SilentlyContinue
  Remove-Item $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
}

$outExe = Join-Path $root 'Timer.exe'
$iconFile = Join-Path $root 'src\app.ico'
$srcFile = Join-Path $root 'src\Program.cs'

Write-Host 'Компиляция Timer.exe...'
& $csc `
  /nologo `
  /target:winexe `
  /platform:x64 `
  /optimize+ `
  "/out:$outExe" `
  "/win32icon:$iconFile" `
  /r:System.dll `
  /r:System.Core.dll `
  /r:System.Drawing.dll `
  /r:System.Windows.Forms.dll `
  /r:System.Web.Extensions.dll `
  "/r:$coreDll" `
  "/r:$wfDll" `
  $srcFile

if ($LASTEXITCODE -ne 0) {
  exit $LASTEXITCODE
}

Write-Host ('Готово: ' + (Join-Path $root 'Timer.exe'))
