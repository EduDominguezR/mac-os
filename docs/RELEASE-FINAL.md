# Release final: paquete con CC2 y EN1

Fecha: 2026-12-13. Fuente: `HEAD` = `831314f` («EN1: Documentar»), exportado con
`git archive HEAD` a `%TEMP%\opencode\PUB-FINAL-2\src-copy` y compilado con `build.ps1`
dentro de la copia (nunca en el proyecto). Codigo de salida del build: **0**.
`dfe8706` es ancestro de `HEAD` (`git merge-base --is-ancestor`, codigo 0).

## Contenido incluido

- **CC2** (`c1c807c` «CC2: Tema neutro en Cápsulas»): el estilo Cápsulas usa paleta neutra clara
  y oscura. `src\ControlCenterCapsules.cs` de la copia coincide con `HEAD` (`git hash-object`).
- **EN1** (`be2b2df`, `009c550`, `dfe8706`, `831314f`): inicio con Windows mediante acceso
  directo opcional, correccion del borde inferior del lanzador y unificacion de las acciones de
  energia con backend falso en pruebas.
- **PERF6** (`01202d0`, `748b4e7`, `e2aa787`, `960e109`, `4d93056`): Isla, siete estados y
  candidato RC2 documentados.
- Sin cambios de codigo desde la ultima regresion completa: `git log dfe8706..HEAD --oneline
  -- src tools\*.cs build.ps1` devuelve solo `831314f` (solo documentacion). La regresion de
  EN1 (`docs\EN1.md`, seccion 4) se hizo sobre este mismo arbol y no se repitio.

## Artefactos y SHA-256

| Archivo | Bytes | SHA-256 |
|---|---:|---|
| `dist\Instalar MacDock.exe` | 1 066 496 | `A7CE3E66C152F80D10976F027F645876F94C83E37AF7FA0BC55FFFC83E04EE32` |
| `dist\Desinstalar MacDock.exe` | 1 066 496 | `A7CE3E66C152F80D10976F027F645876F94C83E37AF7FA0BC55FFFC83E04EE32` |
| `dist\LEEME.txt` | 5 871 | `66DDEF70E950C894C0A91F1C334B85B38FD474DABC2997986381071A730CC7EE` |
| `dist\Inter-licencia-OFL.txt` | 4 377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |
| `Releases\MacDock-Instalador.zip` | 926 376 | `F7CF25609D46183996185E29A2785CE30A013A5C3FEABC5B337111B106A70A16` |
| `Releases\MacDock-Portable.zip` | 463 373 | `34EE9AF741A5C05F3530D5F6D3401379FDA1257704A2CAA8D75727362B608D15` |
| `Releases\MacDock-Portable\MacDock.exe` | 1 066 496 | `A7CE3E66C152F80D10976F027F645876F94C83E37AF7FA0BC55FFFC83E04EE32` |
| `Releases\MacDock-Portable\LEEME.txt` | 732 | `0BCA4870A063095C3CB1CFAECDAD3A1A29CD3C37AC1B5761DCDF712B7FB1B318` |
| `Releases\MacDock-Portable\Inter-licencia-OFL.txt` | 4 377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |
| `Releases\MacDock-Instalador\Instalar MacDock.exe` | 1 066 496 | `A7CE3E66C152F80D10976F027F645876F94C83E37AF7FA0BC55FFFC83E04EE32` |
| `Releases\MacDock-Instalador\Desinstalar MacDock.exe` | 1 066 496 | `A7CE3E66C152F80D10976F027F645876F94C83E37AF7FA0BC55FFFC83E04EE32` |
| `Releases\MacDock-Instalador\LEEME.txt` | 5 871 | `66DDEF70E950C894C0A91F1C334B85B38FD474DABC2997986381071A730CC7EE` |
| `Releases\MacDock-Instalador\Inter-licencia-OFL.txt` | 4 377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |

`dist\Instalar/Desinstalar` y el `MacDock.exe` de los dos ZIP y de ambas carpetas sueltas son el
mismo binario. `Releases\MacDock-Instalador\` es una extraccion suelta del instalador que ya
existia en el arbol; se actualizo con los mismos cuatro archivos del paquete nuevo.

### Hashes anteriores (reemplazados por este paquete)

- `FBA729A309580FCD0E54CB8544B037D191AC086BB45A4E7F05830564F0524675` (RC1, exe en `dist\`).
- `EDA6AC1531FB57965A9ED11DEB25A79DF43375E412B8CC0239B97E00993FE2AB` (RC2, exe).
- `54565851984E278E0ED90041A8919C8251120FACB461F9E6E1DF6FB98635239C` (RC2, instalador ZIP).
- `260E50238903E325932C1EA4BD8AC8A68B9ED64F63240FB60D393A596A5E27F8` (RC2, portable ZIP).
- `DE15165BF427B990EA7575494CC307F91EAB45F2D604BBF77CB639C7C8D50921` (paquete CC2, sin EN1).
- `809DB4F3AD6DFCF0C4D18C715947636BD5798E575CDB1F96B43ED1E4BDE68212` (instalador ZIP, sin EN1).
- `67B3207C9A3E78F6DB55D3F62C940A4B31B06C8CC09625B22E0F04CD6CD2591F` (portable ZIP, sin EN1).

## Verificacion del build

- PE **x64** (`machine=0x8664`). VERSIONINFO: `MacDock`, **3.7.0.0**, original `MacDock.exe`,
  sin descripcion de pre-release.
- Manifiesto embebido con `asInvoker`, `PerMonitorV2` y `supportedOS` de Windows 10.
- Recursos: `Inter-Regular.ttf`, `Inter-Medium.ttf`, `Inter-SemiBold.ttf`, `OFL.txt`.
- Los dos ZIP se abren y extraen sin error; contienen solo los archivos previstos (instalador:
  2 exe, LEEME, licencia; portable: MacDock.exe, LEEME, licencia). El `.exe` de cada ZIP es
  identico al construido.
- `LEEME.txt` portable anuncia el SHA-256 `A7CE3E66...EE32` del ejecutable incluido (leido del ZIP).
- `dist\LEEME.txt` no contiene ninguna cadena SHA-256; nunca la ha tenido, asi que no hay hash
  obsoleto. **PENDIENTE**: no se puede comprobar que «anuncie» el hash porque no lo anuncia.
- El ejecutable release no contiene `MACDOCK_TEST_` ni `PERF_TEST`, ni en ASCII ni en UTF-16LE
  (ambas busquedas sobre los bytes crudos: sin apariciones). **SUPERADA.**
  `Start-MpScan` (estatico) es el unico juicio de Defender: tras cada escaneo se comprueba
  `Get-MpThreatDetection` desde el inicio del escaneo y por ruta, y `Get-MpThreat`. Los 11
  archivos escaneados (ambos exe de `dist\`, los dos ZIP, los exe extraidos y los LEEME de ambas
  carpetas, mas los 13 archivos ya copiados al proyecto) sin detecciones: **SUPERADA**
  (estatico). Un escaneo estatico no prueba el comportamiento en ejecucion.
- Defender: activo. `AntivirusEnabled=True`, `RealTimeProtectionEnabled=True`,
  `AMServiceEnabled=True`, firmas `1.465.81.0` actualizadas el 13/12/2026 a las 05:09:35.

## Copia y comprobacion

Se copiaron a `dist\` los cuatro archivos, a `Releases\` los dos ZIP, y se actualizaron las dos
carpetas sueltas (`MacDock-Portable\` con exe y LEEME nuevos; `MacDock-Instalador\` con exe,
LEEME y licencia nuevos). Los 13 archivos del arbol final coinciden con el build por
`Get-FileHash`; no queda ningun archivo RC1 ni RC2. `Releases\anteriores\` no existe y no se
recreo. `git status` no muestra ningun archivo trackeado borrado y `src\`, `tools\*.cs` y
`build.ps1` siguen limpios.

## Rollback

Dos copias previas completas, verificadas por SHA-256:

- `%TEMP%\opencode\PUB-FINAL\previo\` (paquete anterior mezcla RC1/RC2, 11 archivos).
- `%TEMP%\opencode\PUB-FINAL-2\previo-2\` (paquete sin EN1, esta publicacion): `arbol-antes.txt`
  mas `dist\` y `Releases\` completos.

Para volver atras, copiar de nuevo esos archivos a `dist\` y `Releases\` con
`Copy-Item -LiteralPath ... -Force`.

## Lista manual para el usuario

1. `Get-FileHash -Algorithm SHA256` de los archivos de `dist\` y `Releases\` y comparar con la
   tabla de arriba.
2. Extraer `MacDock-Portable.zip` en una carpeta vacia y ejecutar `MacDock.exe --datos <carpeta>`
   durante 5 minutos. Si Defender avisa, anotar hora y ThreatID; no restaurar ni excluir.
3. Abrir Ajustes > Centro de Control y comprobar Capsulas en claro (blanco) y oscuro (negro), con
   Liquid Glass encendido y apagado; la vista previa debe coincidir.
4. Comprobar el borde inferior del Lanzador y del Centro de Control sin ruido.
5. Probar el aumento del Dock, la Isla, Bloquear/Suspender/Reiniciar/Apagar y «Iniciar con
   Windows» (EN1 incluido). El checklist detallado de energia esta en `docs\EN1.md`, seccion 6.

## PENDIENTE / NO VERIFICADA

- El binario release **no se ejecuto**; toda la evidencia de funcionamiento es del binario
  instrumentado de la misma fuente (`docs\EN1.md`, seccion 4).
- Instalador y desinstalador reales no ejecutados. No se toco `%LOCALAPPDATA%\MacDock`, HKCU Run
  ni Uninstall.
- Windows 10, alto contraste, multi-monitor, 144 Hz, DPI distinto de 125 %, Bluetooth/perifericos
  reales y escritorio real con fondo real bajo cristal.
- Firma digital: el ejecutable no va firmado.
- `dist\LEEME.txt` no anuncia el SHA-256 (ver arriba).
