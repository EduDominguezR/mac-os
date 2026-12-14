# Release final: paquete con CC2

Fecha: 2026-12-13. Fuente: `HEAD` = `8120dfb` («CC2: Medir el cajón del Centro»), exportado con
`git archive HEAD` a `%TEMP%\opencode\PUB-FINAL\src-copy` y compilado con `build.ps1` dentro de
la copia (nunca en el proyecto). Codigo de salida del build: **0**.

## Contenido incluido

- **CC2** (`c1c807c` «CC2: Tema neutro en Cápsulas»): el estilo Cápsulas usa paleta neutra clara
  y oscura. `src\ControlCenterCapsules.cs` y `src\DeviceDrawer.cs` de la copia coinciden con
  `HEAD` (`git hash-object`).
- **PERF6** (`01202d0`, `748b4e7`, `e2aa787`, `960e109`, `4d93056`): Isla, siete estados y
  candidato RC2 documentados.
- **EN1**: no incluido. No existe `docs\EN1.md` ni ningun commit `EN1:` en `HEAD`; el ultimo
  commit es el de CC2.
- No hay commits de codigo posteriores a `8120dfb`; la ultima regresion completa (CC2, binario
  instrumentado) se hizo sobre este mismo arbol. No se repitio.

## Artefactos y SHA-256

| Archivo | Bytes | SHA-256 |
|---|---:|---|
| `dist\Instalar MacDock.exe` | 1 060 352 | `DE15165BF427B990EA7575494CC307F91EAB45F2D604BBF77CB639C7C8D50921` |
| `dist\Desinstalar MacDock.exe` | 1 060 352 | `DE15165BF427B990EA7575494CC307F91EAB45F2D604BBF77CB639C7C8D50921` |
| `dist\LEEME.txt` | 5 871 | `66DDEF70E950C894C0A91F1C334B85B38FD474DABC2997986381071A730CC7EE` |
| `dist\Inter-licencia-OFL.txt` | 4 377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |
| `Releases\MacDock-Instalador.zip` | 922 708 | `809DB4F3AD6DFCF0C4D18C715947636BD5798E575CDB1F96B43ED1E4BDE68212` |
| `Releases\MacDock-Portable.zip` | 461 544 | `67B3207C9A3E78F6DB55D3F62C940A4B31B06C8CC09625B22E0F04CD6CD2591F` |
| `Releases\MacDock-Portable\MacDock.exe` | 1 060 352 | `DE15165BF427B990EA7575494CC307F91EAB45F2D604BBF77CB639C7C8D50921` |
| `Releases\MacDock-Portable\LEEME.txt` | 732 | `91A940E565D2DCB90F9E45BD8988AF0C850A1570F39E7AA3916ACA8AFD9AFFFA` |
| `Releases\MacDock-Portable\Inter-licencia-OFL.txt` | 4 377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |
| `Releases\MacDock-Instalador\Instalar MacDock.exe` | 1 060 352 | `DE15165BF427B990EA7575494CC307F91EAB45F2D604BBF77CB639C7C8D50921` |
| `Releases\MacDock-Instalador\Desinstalar MacDock.exe` | 1 060 352 | `DE15165BF427B990EA7575494CC307F91EAB45F2D604BBF77CB639C7C8D50921` |
| `Releases\MacDock-Instalador\LEEME.txt` | 5 871 | `66DDEF70E950C894C0A91F1C334B85B38FD474DABC2997986381071A730CC7EE` |
| `Releases\MacDock-Instalador\Inter-licencia-OFL.txt` | 4 377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |

`dist\Instalar/Desinstalar` y el `MacDock.exe` de los dos ZIP y de la carpeta portable son el
mismo binario. `Releases\MacDock-Instalador\` es una extraccion suelta del instalador que ya
existia en el arbol al empezar esta tarea (creada fuera de ella, con el RC2); se actualizo con
los mismos cuatro archivos del paquete nuevo para no dejar binarios viejos mezclados.

### Hashes anteriores (SUPERSEDED)

- `FBA729A309580FCD0E54CB8544B037D191AC086BB45A4E7F05830564F0524675` (RC1, exe en `dist\`).
- `EDA6AC1531FB57965A9ED11DEB25A79DF43375E412B8CC0239B97E00993FE2AB` (RC2, exe).
- `54565851984E278E0ED90041A8919C8251120FACB461F9E6E1DF6FB98635239C` (RC2, instalador ZIP).
- `260E50238903E325932C1EA4BD8AC8A68B9ED64F63240FB60D393A596A5E27F8` (RC2, portable ZIP).

## Verificacion del build

- PE **x64** (`machine=0x8664`). VERSIONINFO: `MacDock`, **3.7.0.0**, original `MacDock.exe`.
- Manifiesto embebido con `asInvoker`, `PerMonitorV2` y `supportedOS` de Windows 10.
- Recursos: `Inter-Regular.ttf`, `Inter-Medium.ttf`, `Inter-SemiBold.ttf`, `OFL.txt`.
- Los dos ZIP se abren y extraen sin error; contienen solo los archivos previstos (instalador:
  2 exe, LEEME, licencia; portable: MacDock.exe, LEEME, licencia). El `.exe` de cada ZIP es
  identico al construido.
- `LEEME.txt` portable anuncia el SHA-256 `DE15165B...21` del ejecutable incluido (leido del ZIP).
- `dist\LEEME.txt` no contiene ninguna cadena SHA-256; nunca la ha tenido, asi que no hay hash
  obsoleto. **PENDIENTE**: no se puede comprobar que «anuncie» el hash porque no lo anuncia.
- El ejecutable release no contiene `MACDOCK_TEST_`, `PERF_TEST` ni `MACDOCK_TEST_CC2` (buscado en
  ASCII y UTF-16). No lleva codigo de prueba.
- `Start-MpScan` (estatico) sobre los dos exe de `dist\`, los dos ZIP y los exe extraidos de cada
  ZIP: **sin detecciones**. Un escaneo estatico no prueba el comportamiento en ejecucion.

## Copia y comprobacion

Se copiaron a `dist\` los cuatro archivos y a `Releases\` los dos ZIP; la carpeta portable se
actualizo con el `MacDock.exe` y el `LEEME.txt` del ZIP portable (licencia existente conservada).
Los 13 archivos del arbol final se compararon con `Get-FileHash` contra el build: todos coinciden.
No queda ningun archivo RC1 ni RC2. `Releases\anteriores\` no existe y no se recreo.
`git status` no muestra ningun archivo trackeado borrado y `src\`, `tools\*.cs` y `build.ps1`
siguen limpios.

## Rollback

Copia previa completa (11 archivos, 5,38 MiB) y listado de hashes en
`%TEMP%\opencode\PUB-FINAL\previo\` (`arbol-antes.txt`, `dist\`, `Releases\`). Para volver atras,
copiar de nuevo esos archivos a `dist\` y `Releases\` con `Copy-Item -LiteralPath ... -Force`.

## Lista manual para el usuario

1. `Get-FileHash -Algorithm SHA256` de los archivos de `dist\` y `Releases\` y comparar con la
   tabla de arriba.
2. Extraer `MacDock-Portable.zip` en una carpeta vacia y ejecutar `MacDock.exe --datos <carpeta>`
   durante 5 minutos. Si Defender avisa, anotar hora y ThreatID; no restaurar ni excluir.
3. Abrir Ajustes > Centro de Control y comprobar Capsulas en claro (blanco) y oscuro (negro), con
   Liquid Glass encendido y apagado; la vista previa debe coincidir.
4. Comprobar el borde inferior del Lanzador y del Centro de Control sin ruido.
5. Probar aumento del Dock, Isla, Bloquear/Suspender/Reiniciar/Apagar y «Iniciar con Windows» si
   se usa EN1 (no incluido en este paquete).

## PENDIENTE / NO VERIFICADA

- El binario release **no se ejecuto**; toda la evidencia de funcionamiento es del binario
  instrumentado de la misma fuente.
- Instalador y desinstalador reales no ejecutados. No se toco `%LOCALAPPDATA%\MacDock`, HKCU Run
  ni Uninstall.
- Windows 10, alto contraste, multi-monitor, 144 Hz, DPI distinto de 125 %, Bluetooth/perifericos
  reales y escritorio real con fondo real bajo cristal.
- Firma digital: el ejecutable no va firmado.
- `dist\LEEME.txt` no anuncia el SHA-256 (ver arriba).
