# PERF3

Estado por etapas. Solo lo medido se da por hecho; el resto queda PENDIENTE.

## PERF3-A: renderizado del Dock

### Problemas encontrados

- El fondo se reconstruía en cada fotograma copiando una columna de 1 px a todo el ancho con un bucle por píxel (`RenderSurface.TileColumn`): 1,4 MB y unos 350 000 pasos de 4 bytes por fotograma.
- El resto del coste está repartido: iconos 10-14 ms, presentación 3,5-4,3 ms (copia `Ancho x Alto x 4` por `GetHbitmap` y `UpdateLayeredWindow`), fondo 2,5-4,3 ms, limpiar 0,5 ms, tooltip 0,4-0,5 ms.
- El estado de GDI+ se cambia y se restaura tres veces por icono en cada fotograma (interpolación, desplazamiento de píxel y composición). No se tocó para no alterar el fotograma final.

### Cambios

`src/RenderSurface.cs`, `TileColumn`: cada fila se rellena duplicando el píxel de la columna (`Array.Copy` en potencias de dos) en vez de recorrer los 4 bytes por píxel. Sigue siendo copia de bytes, sin `DrawImage`, para no introducir el redondeo de 1 nivel que ya se rechazó en R3.

### Métricas (banco `tools/Perf1Bench.cs`, 4 periféricos, dos series)

| Caso | Antes p50 / p95 | Después p50 / p95 | Fondo antes -> después |
|---|---|---|---|
| 1,8 - 125 % - 20 | 18,8-22,7 / 21,0-29,4 | 17,9-19,6 / 25,8-26,5 | 2,24-2,60 -> 1,07-1,11 |
| 1,8 - 150 % - 20 | 24,5-24,7 / 32,2-39,1 | 22,5-24,6 / 32,2-38,0 | 4,09-4,34 -> 2,75-3,11 |
| 2,5 - 125 % - 20 | 22,9 / 26,5-31,4 | 21,6-24,1 / 24,8-32,8 | 2,51-2,68 -> 1,15-1,18 |

ms por fotograma. El fondo baja un 50-60 %; el p50 del fotograma, un 10-20 %. El p95 se mueve con el ruido de la máquina (±20 % entre corridas) y no siempre baja.

### Aspecto

24 PNG (100/125/150 %, claro/oscuro, reposo/lupa/tooltip/movimiento) comparados contra el build anterior: 5 466 px distintos en total, 245 por fotograma, delta máximo 224, todos en los dígitos del reloj (dos corridas del mismo binario ya difieren 259 px). El fondo queda byte a byte igual.

### Rechazado

- Tapas del fondo cacheadas en dos bitmaps y copiadas con `CompositingMode.SourceCopy`: 1 500-2 900 px distintos por fotograma por redondeo de GDI+ al recomponer. Revertido sin commit.
- Igual que en PERF2, la superficie premultiplicada directa sigue descartada por aspecto (439 407 px, delta 8).

### Pendiente en esta etapa

- Cachear los iconos por tamaño exacto solo en reposo (durante el movimiento el tamaño cambia cada fotograma).
- Medir y, si procede, quitar los cambios de estado de GDI+ por icono.
- Área sucia y presentación persistente: siguen sin verificarse.

## PERF3-B: SlowTick

Instrumentado bajo `#if PERF_TEST`: cada tarea de `DockForm.SlowTick` lleva una marca de
`Stopwatch` y el banco (`MACDOCK_TEST_SLOWTICK=1`, `DockForm.RunSlowTickProfile`) fuerza todas
las tareas condicionadas en cada tick y mide 125 muestras por tarea. Despues mide 180 s con la
cadencia real. Compilacion `i1` en `%TEMP%\opencode\PERF3\bin\i1`, arbol de `afa6aae`.

| Tarea | Frecuencia | Media por llamada | Total en 180 s reales |
|---|---|---|---|
| Isla: `ExpireBattery` + `ExpireRest` + `TickClock` | 1 s | 0,0003 ms | 0,28 ms |
| `TickWeather` (la red va en otro hilo cada 30 min) | 1 s | 0,0002 ms | 0,14 ms |
| `RefreshWinTapAvailability` | 1 s, solo con la tecla Win | 0,00003 ms | 0,04 ms |
| `UpdateTrayPolicy` | 1 s | 0,0002 ms | 0,07 ms |
| `RefreshRunning` (reintento AUMID) | solo tras evento, acotado a 3 intentos | 0,26 ms | 8 a 23 ms |
| `ApplyRefresh` (sale pronto si no cambia la energia) | 5 s | 0,025 ms | 2,7 ms |
| `UpdateNap` (sale pronto sin bateria) | 3 s | 0,002 ms | 1,0 ms |
| `UpdateLook` (registro, solo con tema automatico) | 30 s | 0,001 ms | 0,08 ms |
| `FixUnderMenuBar` | 2 s | 0,12 ms | 13,6 ms |
| Comprobacion del cursor | 1 s | 0,0004 ms | 0,11 ms |
| `RecycleBinFull` (llamada al shell) | era 5 s, ahora 30 s | 0,46 ms | 5,1 ms (era 30-32 ms) |
| `SystemInformation.PowerStatus` + Isla | 1 s | 0,0067 ms | 2,0 ms |
| `Isla.TickPanel` (en reposo no esta expandida) | 1 s | 0,0004 ms | 0,13 ms |
| Reloj: `TimeText` + cadena | cuando cambia el minuto | 0,015 ms | 21,7 ms (incluye `Render`) |
| Perifericos: `NeedsRepaint` | 30 s | 0,0019 ms | 0,15 ms |

Tick completo con todas las tareas forzadas en cada vuelta: 1,18 ms (suma de tareas 0,89 ms; el
resto son las marcas y las comprobaciones de hora). Con la cadencia real, la suma de tareas es
0,55 ms por segundo.

Clasificacion:

- **Tiempo real:** reloj de la Isla y del Dock. No se tocan.
- **Frecuente y barato (< 0,1 ms):** clima, bandeja, tecla Win, energia, app nap, tema, cursor,
  caducidad de perifericos. No se tocan.
- **Lenta y periodica:** `RecycleBinFull`, 0,46 ms por llamada al shell cada 5 s, sin evento que
  la sustituya. Es la unica consulta con I/O potencial en el hilo de UI.
- **Basada en eventos:** `RefreshRunning` solo corre tras un cambio y se corta a los 3 intentos o
  60 s. `FixUnderMenuBar` consulta la ventana en primer plano cada 2 s (0,12 ms); no hay hook de
  Windows usado en el proyecto que lo haga mas barato sin riesgo, y supone 0,07 ms/s.
- **Bajo demanda:** `UpdateLook` solo escribe el registro con tema automatico activado.

Reducciones aplicadas:

1. `RecycleBinFull` de 5 s a 30 s. El icono de la papelera tarda como maximo 30 s en reflejar un
   vaciado o una restauracion, que es un cambio de estado poco frecuente. De 0,18 ms/s a 0,03 ms/s
   y 6 llamadas menos al shell por minuto.
2. La bateria de perifericos ya no se relee cada 5 minutos si nada la muestra: con Dock, Isla,
   Centro de Control y bateria de la Isla apagados, el temporizador de 5 min queda parado. Se
   reactiva al encender cualquiera de los cuatro (`SyncBatteryRefresh`).
3. Al cerrar la ventana, `SetBatteryHub(false)` ya no recompone el Dock (`closingDock`). Antes
   recompilaba la superficie durante `Dispose` y `Ui.RoundPath` lanzaba `ArgumentException` al
   salir; el banco lo reprodujo de forma sistematica y ahora el cierre termina limpio.

CPU en reposo, tres periodos de 60 s con el bucle de mensajes real (el banco deja la ventana fuera
de pantalla):

| Compilacion | CPU de un nucleo | Private | Handles | GDI/USER |
|---|---|---|---|---|
| i0b (papelera 5 s, sin filtro) | 2,53 / 1,28 / 0,76 % | 37,57 a 37,96 MiB | 539 a 541 | 72/43 a 72/39 |
| i0b, repeticion | 1,82 / 3,57 / 0,91 % | 36,96 a 37,28 MiB | 545 a 550 | 72/39 a 76/41 |
| i1 (cambios de este bloque) | 0,78 / 0,78 / 0,91 % | 36,46 a 36,62 MiB | 531 a 533 | 65/32 |

El ruido externo de la maquina (Defender y OneDrive) mueve el CPU en reposo mas de 2 puntos entre
periodos de la misma compilacion, asi que la diferencia no se puede atribuir al cambio. Lo que si
es deterministico: se eliminan 6 llamadas al shell por minuto y el refresco de perifericos cuando
nadie lo usa. No se puede afirmar una mejora de CPU en reposo con esta medida.

No se encontro I/O bloqueante, COM prolongado ni red en el hilo de UI: el maximo por llamada es
0,46 ms (shell), el registro 1 us y las APIs de pantalla 25 us. No se movio nada a otro hilo.

## BH1-C: popup y navegacion de perifericos

El cuadro del Dock ya no pierde dispositivos: si hay mas filas de las que caben en la pantalla se
recorre con la rueda, las flechas, AvPag/RePag, Inicio y Fin. La seleccion se mantiene visible al
desplazar y una barra fina a la derecha indica la posicion. Un clic sobre un anillo del Dock abre el
cuadro con ese dispositivo elegido; si ya esta abierto, cambia la seleccion en vez de cerrarlo.

Recursos graficos: el rayo de carga reutiliza dos lapices (claro/oscuro) y una brocha por color; el
centro de Control reutiliza los lapices del halo y del anillo de seleccion en vez de crear uno por
evento de raton. No se anadieron temporizadores ni dependencias.

Prueba `MACDOCK_TEST_BH1C` (`DockForm.RunBh1C`):

| Comprobacion | Resultado |
|---|---|
| Cuadro con 40 dispositivos | 19 filas visibles y el alto cabe en la pantalla (comprobado) |
| Inicio / Fin / RePag / rueda | la seleccion llega a la ultima fila y la mantiene visible |
| Clic en un anillo con el cuadro abierto | cambia la seleccion (manual: clic real) |
| 2000 anillos con carga | 35 pinceles cacheados, 11 creaciones del rayo, GDI +0 |
| Regresion BH1-R (3 anillos, +N, orden, ocultos) | SUPERADA |
| Regresion BH1-B (popup, isla, reposo) | SUPERADA: isla 60 aperturas +0,03 MiB, reposo 36,32 MiB y 0,000 % |

Capturas: `%TEMP%\opencode\BH1\capturas\popup-desplazado.png` (claro, seleccion en la fila 25).

NO VERIFICADO: clic con raton real sobre un anillo y sobre la barra del cuadro, rueda con hardware,
DPI reales distintos de 100 %, lector de pantalla y Windows 10.

## Deuda de PERF3-A y PERF3-D: revision

Base: compilacion `i2` (`4600350`), banco `tools/Perf1Bench.cs` y banco de movimiento. Fecha
2026-12-12.

PERF3-A dejo tres pendientes. Estado tras revisarlos:

1. **Iconos cacheados por tamano exacto en reposo.** En reposo el paso de 4 px no cambia, asi que
   la cache actual ya acierta; durante el movimiento el tamano cambia cada fotograma y un cache
   exacto solo anadiria entradas. No se cambio.
2. **Cambios de estado de GDI+ por icono.** Se probo agrupar los tres modos (interpolacion,
   desplazamiento de pixel y composicion) por tramos de iconos en vez de por icono. Una corrida:
   p50 total 8,94-24,55 -> 10,62-26,08 ms e iconos 5,05-14,21 -> 5,52-16,30 ms, pero tambien
   subieron fases que el cambio no toca (presentar +0,4-0,6 ms) y fondo. Sin mejora atribuible;
   revertido sin commit.
3. **Area sucia y presentacion persistente.** No se intento: no hay medida que justifique el
   riesgo de romper el fotograma final.

Fotograma actual del banco (p50 por fase, 8 casos): total 8,9-24,6 ms; iconos 5,1-14,2; fondo
0,8-2,8; presentar 2,1-4,4; limpiar 0,28-0,73; reloj 0,34-0,50; perifericos 0,54-0,71. Los iconos
siguen siendo la palanca, y ya estan preescalados por pasos de 4 px.

Limites de PERF3-D: siguen tal cual. Banco de movimiento con esta compilacion: expansion p95 1,99,
contraccion 1,02, panel 1,50-1,66 y caratula 2,02 ms (mediana de 5 series). Ciclos de 60: Private
+0,49 / +0,03 / +0,00 MiB, handles -3 / +3 / +3, GDI/USER 25/18 -> 25/19, sin timers al terminar.
El panel saliente congelado, la copia de 64 px como desenfoque y el fantasma de 1,5 % no se tocan:
un panel saliente vivo exige dibujar dos veces por fotograma y las otras dos alternativas empeoran
el resultado sin bajar el coste.

## PERF3-C: validacion global

Base: `4600350` (tras PERF3-B y BH1-C). Dos compilaciones en `%TEMP%\opencode\PERF3\bin`:

- `i4`: instrumentada (`/define:L1_TEST,PERF_TEST`, con `tools`), SHA-256 `19EF43E6...`, es la que se ejecuta.
- `rel2`: release (`build-rel.ps1`, sin defines de prueba, sin `tools`), SHA-256 `007B8B4F...`, 1.058.816 bytes. Compila; no se ejecuto en esta pasada.

Defender escaneo ambos binarios antes de ejecutar; sin amenazas. Ninguna escritura en `dist\` ni
`Releases\`.

Regresion completa sobre `i4` (una pasada por prueba):

| Prueba | Resultado |
|---|---|
| `T1` | SUPERADA. Private 24,58 -> 25,59 MiB en 60 ciclos, handles 273 fijos, GDI/USER 31/21 fijos |
| `BH1` | SUPERADA. Reposo con perifericos 36,72 MiB y 0,000 %; sin perifericos 35,96 MiB; 3-4 composiciones en 3 min |
| `BH1-B` | SUPERADA. Centros 60+60: +0,01 MiB, handles 260 fijos. Isla 60 aperturas: +0,02 MiB, handles 295 fijos. Reposo con isla 36,12 MiB y 0,000 % |
| `BH1-C` | SUPERADA. 40 dispositivos, 19 filas visibles, navegacion completa; 2000 anillos con carga: 35 pinceles, 11 creaciones del rayo, GDI +0 |
| `BH1-R` | SUPERADA. Tres anillos, +N, orden estable y ocultos |
| Perfil SlowTick | OK. 179 llamadas por tarea en la ventana; coste total mayor: reloj de texto 23,06 ms, ventana bajo la barra 17,45 ms, reintento AUMID 8,30 ms; el resto <= 6 ms |
| Movimiento de la Isla | OK. p95: expansion 3,61, contraccion 2,20, panel 2,79-3,33, caratula 3,98 ms (una serie con max 11,57). Ciclos de 60: +0,46 / +0,11 / +0,17 MiB; handles -3 / +3 / -11 al final; GDI/USER 25/18 -> 25/19; sin timers |
| Banco de fotogramas | 8 casos: p50 total 9,1-27,3 ms, p95 13,8-38,2; iconos 5,1-16,7, fondo 0,7-3,2, presentar 2,1-5,3; gen0 ~0,1/s |

Reposo (mediana de 3x60 s) queda en 35,96-36,72 MiB y 0,000 % de CPU: el Dock solo roza el borde
superior del objetivo de 25-35 MiB y con la Isla activa queda en 36,12 MiB. Los handles y el GDI no
crecen en ninguna prueba de 60 ciclos.

La maquina es la misma y ruidosa: el banco de movimiento dio p95 1,99/1,02/1,66/1,50/2,02 ms en la
pasada anterior (seccion de deuda, `i2`) y 3,61/2,20/3,33/2,79/3,98 en esta. La diferencia es ruido;
no se atribuye a codigo.

NO VERIFICADO en esta etapa: ejecucion del binario release, equipos con Windows 10, DPI distintos
de 100 %, hardware de audio/brillo real, lector de pantalla y raton/rueda reales sobre el cuadro de
perifericos.

## PERF3-D, Release Candidate

- PERF3-D: cerrado; motor de movimiento de la Isla, con mediciones antes/despues. Ver `docs/DYNAMIC-ISLAND-MOTION.md`.
- Release Candidate: preparado el 2026-12-12 desde `4508481` con `build.ps1`; artefactos, hashes y pruebas manuales en `docs/RC-1.0.md`. El binario release no se ejecuto (regresion sobre la compilacion instrumentada del mismo codigo).
