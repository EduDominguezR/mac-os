# PERF5: copia 1:1 de iconos, memoria retenida y pico de CPU

Base: `c140a1b` (codigo `110a0a0`). Compilaciones en `%TEMP%\opencode\PERF5`. Nada se ejecuto
desde `dist\` y no se regenero el paquete.

## 1. Variante C: copia 1:1 en pixel entero (decision del usuario, sin commit)

El parche aplica una sola regla de redondeo (`Math.Round` con `AwayFromZero`) y dibuja con
`DrawImageUnscaled` solo cuando el tamano del icono coincide exactamente con el bitmap de cache.
En el resto de casos (lupa) se mantiene `DrawImage` bilineal.

Barrido lento (400 fotogramas, 1,8x/125 %, 120 px de recorrido): **error maximo de posicion
0,500 px**, **0 reversiones** y 0 px de salto hacia atras. La posicion entera no oscila.

Mediana de 3 series alternadas A,C,A,C,A,C (20 elementos, una corrida por serie):

| Caso | A p50 / p95 / max | C p50 / p95 / max | Iconos A -> C |
|---|---:|---:|---:|
| 1,8x - 100 % | 12,15 / 14,45 / 21,10 ms | 10,95 / 12,44 / 13,43 ms | 7,31 -> 5,70 |
| 1,8x - 125 % | 17,79 / 19,81 / 26,71 ms | 15,03 / 20,52 / 23,05 ms | 10,41 -> 7,80 |
| 2,5x - 125 % | 21,49 / 25,34 / 36,07 ms | 18,93 / 21,35 / 27,31 ms | 13,38 -> 10,56 |
| 1,8x - 150 % | 22,97 / 32,37 / 34,73 ms | 19,39 / 28,48 / 39,50 ms | 14,08 -> 10,05 |

p50 baja 10-16 % e iconos 21-29 %. El p95 mejora en 100 %, 2,5x y 150 %, y empeora 0,7 ms en 125 %
(ruido de +-20 %). Aspecto: el mismo mecanismo medido en PERF4 dio **1 194 435 px distintos y delta
221**; el cambio es deliberado y debe decidirlo el ojo humano.

Artefactos (sin ejecutar):

| Binario | Bytes | SHA-256 |
|---|---:|---|
| `%TEMP%\opencode\PERF5\AB\A\MacDock.exe` | 1 060 352 | `1323DA4326E33EB6D2FE8DAEF91351DDAA65D1BDFDF02FE8E872B92B177E560F` |
| `%TEMP%\opencode\PERF5\AB\C\MacDock.exe` | 1 060 352 | `B3DD681DD9E7537553AC4477933C8AFFBD27B1D72C507C48A94BFD3FF0F299D1` |

Comparacion a 4x (arriba A, abajo C): `%TEMP%\opencode\PERF5\comparacion\reposo-4x.png` y
`barrido-4x.png`. Parche listo en `%TEMP%\opencode\PERF5\parches\c-blit-1a1.diff`. Si el usuario lo
aprueba:

```powershell
git apply "%TEMP%\opencode\PERF5\parches\c-blit-1a1.diff"
git add src/Dock.cs
git commit -m "PERF5: Copia 1:1 de iconos en pixel entero"
```

## 2. Memoria retenida tras cerrar Centro y Lanzador

Pasada de diagnostico (proceso aislado, sin Isla ni perifericos): Private, handles y memoria
administrada antes/despues. Los objetos del Centro ya se liberan en `OnFormClosed`
(`ReleaseCapsuleBackdrop`, `DisposeGlassMaterial`, `DisposeResources`).

| Momento | Private | Handles | GDI/USER | Administrada |
|---|---:|---:|---|---:|
| Base | 32,45 MiB | 504 | 60/35 | 1,66 MiB |
| Centro cerrado (+3 s) | 37,93 MiB | 662 (+158) | 62/37 | 2,85 MiB |
| Lanzador cerrado (+3 s) | 42,88 MiB | 750 (+88) | 69/40 | 4,43 MiB |
| Tras soltar la cache del Lanzador | 42,94 MiB | 750 | 69/40 | 4,50 MiB |
| Tras GC de diagnostico (no forma parte del producto) | 40,97 MiB | 737 | 69/41 | 1,16 MiB |

Contenido retenido y propietario:

| Objeto | Tamano | Propietario | Necesario cerrado |
|---|---|---|---:|
| `glassSharp` + `glassBlur` del Centro (24 bpp, tamano de ventana) | ~0,6-0,7 MiB cada uno | Centro; se liberan al cerrar | No |
| Objetos administrados del Centro | ~1,19 MiB | CLR (heap) | No |
| Handles del kernel tras el Centro | +158 | COM/Shell/WMI del sistema; persisten tras GC | No, pero no son nuestros |
| Cache de catalogo del Lanzador | 137 entradas, 13 589 caracteres (~0,11 MiB) | Estatica de `Launcher` | No |
| Objetos administrados del Lanzador | ~1,58 MiB | CLR (heap) | No |
| Handles del kernel tras el Lanzador | +88 | COM/Shell; persisten tras GC | No, pero no son nuestros |

Se probo a liberar la unica cache propia identificable (`Launcher.ReleaseCaches`, 137 entradas):
**Private no bajo** (42,88 -> 42,94 MiB) y la reapertura en frio tardo **296 ms** (objetivo <= 250).
El catalogo pesa 0,11 MiB y vive en el heap administrado; el GC de diagnostico recupero 1,97 MiB
Privada y solo 13 handles, pero un GC periodico es cosmetica prohibida. No se implemento el
temporizador de 20 s y los cambios se revirtieron sin commit: no cumple el criterio de 1,5 MiB por
componente ni el de 250 ms. La Isla (2,18 MiB) no se toca.

## 3. El pico de ~0,3 % de CPU

Instrumentacion `MACDOCK_TEST_PERF5=1` (solo `PERF_TEST`): 30 minutos con Isla, perifericos y
BatteryHub en proceso aislado, CPU del proceso por segundo (`GetProcessTimes`) y milisegundos por
tarea de SlowTick en ese segundo. `%TEMP%\opencode\PERF5\runs\burn.txt`.

Resultado: 6 305,9 ms en 1 800 s (**0,35 % de un nucleo**), **ningun segundo por encima de 50 ms**;
el peor fue 31,3 ms en el arranque (s=4). La distribucion de las 1 800 muestras es exactamente:
1 431 segundos con 0 ms, 334 con 15,6 ms y 35 con 31,3 ms. **Todas las muestras son multiplos de
15,625 ms**, la resolucion del reloj de `GetProcessTimes` (64 Hz). Una ventana de 60 s recibe unas
12,5 marcas de 15,625 ms = 195 ms = 0,31 % de un nucleo: ese es el supuesto pico de 0,30-0,31 %, y
por eso desaparece al repetir (depende de cuantas marcas caen dentro de la ventana). No es un pico
de trabajo.

Trabajo atribuido en 30 min (suma de tareas de SlowTick): 394,9 ms, sobre todo reloj de texto
242,5 ms, papelera 135,1 ms y reintento AUMID 17,3 ms. Los 5,9 s restantes son el bucle de mensajes,
temporizadores de la Isla y trabajo repartido por debajo de la resolucion de medida; no hay una
tarea correlacionada con los segundos de 15,6 ms. No se cambio nada.

## 4. Regresion (compilacion `i1`, HEAD + instrumentacion)

| Prueba | Resultado |
|---|---|
| T1 | SUPERADA. 60 ciclos: Private 25,99 MiB, 272 handles, GDI/USER 31/21 |
| BH1 | SUPERADA. Reposo +0,80 MiB y +0,000 pp (con perifericos 37,18 / sin 36,37 MiB) |
| BH1-B | SUPERADA. Isla 60 aperturas +0,02 MiB; reposo 36,44 / 36,24 MiB y 0,000 % |
| BH1-C | SUPERADA. 40 filas; 2000 anillos con carga, 35 pinceles, 11 creaciones, GDI +0 |
| BH1-R | SUPERADA |
| SlowTick | OK. Perifericos 0,272 ms en 178 llamadas; AUMID 11,381 ms (el resto <= 6 ms) |
| Movimiento de la Isla | OK. Sin timers al terminar |
| Banco de fotograma | 8 casos: p50 8,7-23,1 ms; iconos 4,8-13,9; presentar 2,0-4,3 (ruido habitual) |
| Handles/GDI | Planos en las pruebas de 60 ciclos; GDI +0 en 2000 anillos |

## NO VERIFICADO

- La variante C en el escritorio real, con iconos de apps de verdad y a 144 Hz, multimonitor,
  DPI distinto de 100/125/150, pantalla completa exclusiva, raton/rueda fisicos y Windows 10.
- La reapertura en caliente del Lanzador no se volvio a medir; la referencia de PERF4 es 58,67 ms.
- La latencia en frio se midio una vez (296 ms) y con el catalogo sintetico del equipo.
