param(
    [string]$Proceso = 'MacDock',
    [int]$Muestras = 3,
    [double]$IntervaloSeg = 5,
    [int]$Cada = 1
)
$ErrorActionPreference = 'Stop'
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class MedirGui {
    [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr process, int kind);
}
'@
$p = Get-Process -Name $Proceso -ErrorAction Stop | Select-Object -First 1
$cores = [Environment]::ProcessorCount
$filas = New-Object System.Collections.ArrayList
$prevCpu = $p.TotalProcessorTime.TotalSeconds
$prevAt = Get-Date
for ($i = 1; $i -le $Muestras; $i++) {
    Start-Sleep -Milliseconds ([int]($IntervaloSeg * 1000))
    $p.Refresh()
    $now = Get-Date
    $cpuNow = $p.TotalProcessorTime.TotalSeconds
    $wall = ($now - $prevAt).TotalSeconds
    $cpu = if ($wall -gt 0) { ($cpuNow - $prevCpu) / $wall * 100 / $cores } else { 0 }
    $prevCpu = $cpuNow; $prevAt = $now
    $fila = [pscustomobject]@{
        N = $i
        PrivateMiB = [math]::Round($p.PrivateMemorySize64 / 1MB, 2)
        WorkingSetMiB = [math]::Round($p.WorkingSet64 / 1MB, 2)
        Handles = $p.HandleCount
        GDI = [MedirGui]::GetGuiResources($p.Handle, 0)
        USER = [MedirGui]::GetGuiResources($p.Handle, 1)
        Hilos = $p.Threads.Count
        CPU = [math]::Round($cpu, 3)
    }
    [void]$filas.Add($fila)
    if ($Cada -le 1 -or ($i % $Cada) -eq 0 -or $i -eq $Muestras) {
        Write-Output ("{0}: Private={1} MiB WS={2} MiB handles={3} GDI/USER={4}/{5} hilos={6} CPU={7}%" -f `
            $fila.N, $fila.PrivateMiB, $fila.WorkingSetMiB, $fila.Handles, $fila.GDI, $fila.USER, $fila.Hilos, $fila.CPU)
    }
}
function Rango($nombre, $valores) {
    $s = @($valores | Sort-Object)
    $n = $s.Count
    $mediana = if ($n % 2 -eq 1) { $s[[int](($n - 1) / 2)] } else { [math]::Round(($s[$n / 2 - 1] + $s[$n / 2]) / 2, 2) }
    "{0}: mediana={1} rango={2}-{3}" -f $nombre, $mediana, $s[0], $s[$n - 1]
}
Write-Output ("Mediana de {0} muestras cada {1} s:" -f $Muestras, $IntervaloSeg)
Rango 'Private MiB' $filas.PrivateMiB
Rango 'WorkingSet MiB' $filas.WorkingSetMiB
Rango 'handles' $filas.Handles
Rango 'GDI' $filas.GDI
Rango 'USER' $filas.USER
Rango 'hilos' $filas.Hilos
Rango 'CPU %' $filas.CPU
