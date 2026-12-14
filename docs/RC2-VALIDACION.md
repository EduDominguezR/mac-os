# Candidato RC2: validacion

Fecha: 2026-12-12. Codigo `e2aa787` (desde RC1 solo cambio `src\Dock.cs` con el diagnostico de
PERF4; el resto del producto es el mismo). Compilado con `build.ps1` desde `git archive HEAD`
extraido en `%TEMP%\opencode\RC2\src-copy`, sin ejecutar el binario release. Nada se copio a
`dist\` ni a `Releases\`: la copia queda **pendiente de aprobacion** y este candidato no se llama
version definitiva.

## Artefactos (en `%TEMP%\opencode\RC2\src-copy`)

| Archivo | Bytes | SHA-256 |
|---|---:|---|
| `dist\Instalar MacDock.exe` | 1 060 352 | `EDA6AC1531FB57965A9ED11DEB25A79DF43375E412B8CC0239B97E00993FE2AB` |
| `dist\Desinstalar MacDock.exe` | 1 060 352 | `EDA6AC1531FB57965A9ED11DEB25A79DF43375E412B8CC0239B97E00993FE2AB` |
| `dist\LEEME.txt` | 5 871 | `66DDEF70E950C894C0A91F1C334B85B38FD474DABC2997986381071A730CC7EE` |
| `dist\Inter-licencia-OFL.txt` | 4 377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |
| `Releases\MacDock-Instalador.zip` | 922 832 | `54565851984E278E0ED90041A8919C8251120FACB461F9E6E1DF6FB98635239C` |
| `Releases\MacDock-Portable.zip` | 461 606 | `260E50238903E325932C1EA4BD8AC8A68B9ED64F63240FB60D393A596A5E27F8` |

Los dos `.exe` son el mismo binario (hash identico) y el `MacDock.exe` de ambos zip tambien. El
`LEEME.txt` y la licencia no cambiaron respecto a RC1. El `LEEME.txt` portable (732 bytes dentro
del zip) anuncia el SHA-256 `EDA6AC15...93FE2AB`, comprobado leyendo el zip sin extraerlo.
Compilado desde `e2aa787`; el commit que anade este documento no toca `src\`, `tools\` ni
`build.ps1`.

## Verificado

- `build.ps1` termino con codigo 0 desde `src-copy`.
- VERSIONINFO: `MacDock`, `3.7.0.0`, archivo original `MacDock.exe`; PE **x64**.
- Manifiesto embebido: `asInvoker`, `PerMonitorV2` y `supportedOS` de Windows 10.
- Recursos embebidos: `Inter-Regular.ttf`, `Inter-Medium.ttf`, `Inter-SemiBold.ttf`, `OFL.txt`.
- No se anadieron `GC.Collect`, trim de Working Set, temporizadores permanentes, dependencias nuevas
  ni cambios en Defender. Los `GC.Collect`/`SetProcessWorkingSetSize` que hay son los existentes y
  se disparan por interaccion o al cerrar una ventana, no por un temporizador periodico.
- Los dos zip contienen los archivos previstos y el `LEEME.txt` portable anuncia el SHA-256 del
  ejecutable incluido (comprobado leyendo el zip sin extraerlo).
- `Start-MpScan` sobre el ejecutable compilado no detecto amenazas. Un escaneo estatico no prueba
  el comportamiento en ejecucion; el binario release no se ejecuto.
- Regresion sobre la compilacion instrumentada `i2` (mismos fuentes, defines `L1_TEST,PERF_TEST`):
  T1, BH1, BH1-B, BH1-C, BH1-R, SlowTick, movimiento de la Isla, auditoria de transiciones, banco
  de fotograma y 60 ciclos. Detalle en `docs\PERF6.md`.
- `dist\` y `Releases\` conservan exactamente los SHA-256 del inicio (comparado archivo a archivo).

## Instalacion en seco

No se ejecuto `tools\instalar.ps1` ni `Instalar MacDock.exe`; solo se reviso el codigo:

- `tools\instalar.ps1`: cierra solo los procesos `MacDock`, respalda el binario anterior como
  `MacDock.<fecha>.exe.bak`, copia el nuevo, confirma el SHA-256 y restaura el respaldo si falla.
- `Setup.cs` (`Install`): instala por usuario en `%LOCALAPPDATA%\MacDock`, escribe la clave
  `HKCU\...\Uninstall\MacDock`, crea el acceso de Inicio y los del menu, y no aplica ajustes de
  Windows ni pide administrador. `Uninstall` conserva configuracion y respaldos.
- **PENDIENTE**: ejecutar instalador y desinstalador reales, y comprobar el arranque con Windows.

## NO VERIFICADO

- El binario release no se ejecuto: toda la regresion usa la compilacion de prueba.
- Instalacion real, desinstalacion real y arranque automatico.
- Escritorio real con varios monitores, 144 Hz, DPI distinto de 125 %, Windows 10, raton y rueda
  fisicos, audio real y lector de pantalla.
- Firma digital: el ejecutable no va firmado, igual que en las versiones anteriores.

## Copia a `dist\` y `Releases\` (STOP GATE)

No ejecutar hasta que el usuario lo apruebe. Comandos exactos:

```powershell
# 1. Cerrar MacDock si esta abierto (no toca nada mas)
Get-Process MacDock -ErrorAction SilentlyContinue | ForEach-Object {
    Start-Process -FilePath $_.Path -ArgumentList '--exit' -Wait
}

# 2. Copiar el paquete
$rc  = "$env:TEMP\opencode\RC2\src-copy"
$dst = "C:\Users\reyes\OneDrive\Documentos\Proyecto predeterminado\mac-os-main"
Copy-Item "$rc\dist\Instalar MacDock.exe"    "$dst\dist\" -Force
Copy-Item "$rc\dist\Desinstalar MacDock.exe" "$dst\dist\" -Force
Copy-Item "$rc\dist\LEEME.txt"               "$dst\dist\" -Force
Copy-Item "$rc\dist\Inter-licencia-OFL.txt"  "$dst\dist\" -Force
Copy-Item "$rc\Releases\MacDock-Instalador.zip" "$dst\Releases\" -Force
Copy-Item "$rc\Releases\MacDock-Portable.zip"   "$dst\Releases\" -Force

# 3. Verificar (debe coincidir con la tabla de arriba)
Get-FileHash "$dst\dist\Instalar MacDock.exe","$dst\dist\Desinstalar MacDock.exe",
    "$dst\dist\LEEME.txt","$dst\dist\Inter-licencia-OFL.txt",
    "$dst\Releases\MacDock-Instalador.zip","$dst\Releases\MacDock-Portable.zip" -Algorithm SHA256 |
    Select-Object Hash,Path
```

Despues de copiar, confirmar que los seis hashes coinciden; si alguno no coincide, no publicar.
