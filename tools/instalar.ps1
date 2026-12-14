param(
    [Parameter(Mandatory = $true)][string]$Exe
)
$ErrorActionPreference = 'Stop'
$origen = (Resolve-Path -LiteralPath $Exe).Path
$sha = (Get-FileHash -LiteralPath $origen).Hash
$destino = Join-Path $env:LOCALAPPDATA 'MacDock\MacDock.exe'
$vivos = @(Get-Process -Name MacDock -ErrorAction SilentlyContinue)
if ($vivos.Count -gt 0) { $destino = $vivos[0].Path }
$dir = Split-Path -Parent $destino

foreach ($proc in $vivos) {
    try { Start-Process -FilePath $proc.Path -ArgumentList '--exit' -Wait | Out-Null } catch { }
    if (-not $proc.HasExited) { [void]$proc.WaitForExit(15000) }
}
Start-Sleep -Milliseconds 400

$respaldo = $null
if (Test-Path -LiteralPath $destino) {
    $sello = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $respaldo = Join-Path $dir ("MacDock.$sello.exe.bak")
    Copy-Item -LiteralPath $destino -Destination $respaldo -Force
}

try {
    $nuevo = "$destino.nuevo"
    Copy-Item -LiteralPath $origen -Destination $nuevo -Force
    Copy-Item -LiteralPath $nuevo -Destination $destino -Force
    Remove-Item -LiteralPath $nuevo -Force
    if ((Get-FileHash -LiteralPath $destino).Hash -ne $sha) { throw 'La copia no coincide con el binario nuevo' }
    $app = Start-Process -FilePath $destino -PassThru
    $ok = $false
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 500
        $app.Refresh()
        if ($app.HasExited) { continue }
        try { if ((Get-FileHash -LiteralPath $app.Path).Hash -eq $sha) { $ok = $true; break } } catch { }
    }
    if (-not $ok) { throw 'El hash del ejecutable en ejecucion no coincide' }
    Write-Output "OK PID=$($app.Id) SHA=$sha Respaldo=$respaldo"
}
catch {
    if ($respaldo -and (Test-Path -LiteralPath $respaldo)) {
        Copy-Item -LiteralPath $respaldo -Destination $destino -Force
        Start-Process -FilePath $destino | Out-Null
        Write-Output "FALLO: $($_.Exception.Message). Respaldo restaurado."
    } else {
        Write-Output "FALLO: $($_.Exception.Message). No habia respaldo."
    }
    exit 1
}

$baks = @(Get-ChildItem -LiteralPath $dir -Filter 'MacDock.*.exe.bak' | Sort-Object LastWriteTime -Descending)
$baks | Select-Object -Skip 3 | Remove-Item -Force
Write-Output "Copias .bak conservadas: $([math]::Min(3, $baks.Count))"
