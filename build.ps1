# Compila MacDock con el compilador de C# que ya trae Windows (.NET Framework 4.x). No necesita instalar nada.
# Uso:  .\build.ps1
# Resultado: dist\  (Instalar MacDock.exe, Desinstalar MacDock.exe, LEEME.txt, licencia de Inter)
#            Releases\MacDock-Instalador.zip y Releases\MacDock-Portable.zip

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "src"
$build = Join-Path $root "build"
$dist = Join-Path $root "dist"
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "No se encontro el compilador de C# de .NET Framework 4 ($csc)." }

New-Item -ItemType Directory -Force $build, $dist | Out-Null
$cs = "Native.cs", "RenderSurface.cs", "Dock.cs", "Ajustes.cs", "DockPreview.cs", "Setup.cs", "Saver.cs", "SysToggles.cs", "Stack.cs", "MenuBar.cs", "SystemActions.cs", "DeviceDrawer.cs", "Ui.cs", "FileOps.cs", "QuickLook.cs", "Calc.cs", "Spotlight.cs", "Finder.cs", "ShellMenu.cs", "WinWatch.cs", "WindowAnimations.cs", "PowerActions.cs" | ForEach-Object { Join-Path $src $_ }
$cs += "BatteryHub.cs", "PnpBatteryProvider.cs", "PeripheralBattery.cs", "Island.cs", "IslandWeather.cs", "MediaMonitor.cs", "Lyrics.cs", "ControlCenterCapsules.cs", "WindowsPreferences.cs", "LegacySettings.cs", "InstallerBackups.cs", "ShellIconRecovery.cs", "AdminRestart.cs" | ForEach-Object { Join-Path $src $_ }
$cs += @("Launcher.cs", "LauncherSurface.cs", "DisplayGeometry.cs", "AjustesControls.cs" | ForEach-Object { Join-Path $src $_ })
$res = @(
    "/resource:$src\fonts\Inter-Regular.ttf,Inter-Regular.ttf",
    "/resource:$src\fonts\Inter-Medium.ttf,Inter-Medium.ttf",
    "/resource:$src\fonts\Inter-SemiBold.ttf,Inter-SemiBold.ttf",
    "/resource:$src\fonts\OFL.txt,OFL.txt")
$out = Join-Path $build "MacDock.exe"
$args2 = @("/nologo", "/target:winexe", "/platform:x64", "/optimize+", "/codepage:65001", "/win32icon:$src\dock.ico", "/win32manifest:$src\MacDock.manifest") + $res +
         @("/out:$out", "/r:System.Windows.Forms.dll", "/r:Accessibility.dll", "/r:System.Drawing.dll", "/r:System.Data.dll", "/r:System.Core.dll", "/r:Microsoft.CSharp.dll", "/r:System.Runtime.Serialization.dll", "/r:System.Management.dll", "/r:System.Web.Extensions.dll", "/r:System.Xml.Linq.dll") + $cs
& $csc @args2
if ($LASTEXITCODE -ne 0) { throw "La compilacion fallo." }

Copy-Item $out (Join-Path $dist "Instalar MacDock.exe") -Force
Copy-Item $out (Join-Path $dist "Desinstalar MacDock.exe") -Force
Copy-Item (Join-Path $src "LEEME.txt") $dist -Force
Copy-Item (Join-Path $src "fonts\OFL.txt") (Join-Path $dist "Inter-licencia-OFL.txt") -Force

$zipDir = Join-Path $root "Releases"; New-Item -ItemType Directory -Force $zipDir | Out-Null
$zip = Join-Path $zipDir "MacDock-Instalador.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
$package = "Instalar MacDock.exe", "Desinstalar MacDock.exe", "LEEME.txt", "Inter-licencia-OFL.txt" | ForEach-Object { Join-Path $dist $_ }
Compress-Archive -LiteralPath $package -DestinationPath $zip
Write-Host "Listo: $zip" -ForegroundColor Green

$portable = Join-Path $build "portable"
New-Item -ItemType Directory -Force -Path $portable | Out-Null
Copy-Item -LiteralPath $out -Destination (Join-Path $portable "MacDock.exe") -Force
Copy-Item -LiteralPath (Join-Path $src "fonts\OFL.txt") -Destination (Join-Path $portable "Inter-licencia-OFL.txt") -Force
$portableReadme = (Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $src "LEEME-portable.txt")).
    Replace('{EXE_SHA256}', (Get-FileHash -Algorithm SHA256 -LiteralPath $out).Hash)
Set-Content -Encoding UTF8 -LiteralPath (Join-Path $portable "LEEME.txt") -Value $portableReadme.TrimEnd()
$portableZip = Join-Path $zipDir "MacDock-Portable.zip"
$package = "MacDock.exe", "LEEME.txt", "Inter-licencia-OFL.txt" | ForEach-Object { Join-Path $portable $_ }
Compress-Archive -LiteralPath $package -DestinationPath $portableZip -Force
Write-Host "Listo: $portableZip" -ForegroundColor Green
