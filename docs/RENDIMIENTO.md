# Rendimiento

Solo se recoge lo medido. Cada cifra indica fecha, compilación y condiciones cuando constan en el
origen; si no constan, se dice. Lo que no se midió queda **NO VERIFICADO**. Los detalles completos
están en [`validacion-final.md`](validacion-final.md), [`PERF3.md`](PERF3.md) y
[`PERF4.md`](PERF4.md).

## Reposo (memoria privada, CPU, handles y GDI)

Medición en primer plano, mediana de 3 tomas de 60 s, `Diagnostico=0`, proceso aislado. Fecha
2026-12-12, compilación `4600350` y `1.06 MB` de binario (PERF3-C), salvo donde se indique.

| Estado | Private | CPU de un núcleo | Handles | GDI/USER |
|---|---:|---:|---:|---|
| Dock solo (33,77 MiB base) | 33,77 MiB | 0,000 % | 491 | 57/24 |
| Dock + Isla (por defecto) | 35,95 MiB | 0,000 % | 491 | 65/29 |
| + Periféricos (Dock/Isla) | 36,04 MiB | 0,000 % | 490 | 65/30 |
| + Centro de Control (abierto y cerrado) | 40,20 MiB | 0,000 % | 632 | 70/38 |
| + Lanzador (abierto y cerrado) | 41,67 MiB | 0,000 % | 680 | 76/38 |
| + Vista previa (activada) | 41,70 MiB | 0,000 % | 674 | 76/38 |

Fuente: PERF4, `%TEMP%\opencode\PERF4\runs\mem-i4.txt` (12/12/2026). El Centro y el Lanzador
retienen memoria y handles después de cerrarse; no se consideró una fuga porque no crece en 60
ciclos, pero el dato es el observado.

Pruebas de la misma etapa (PERF3-C, compilación `i4`, 12/12/2026):

| Prueba | Private | Handles | GDI/USER |
|---|---|---|---|
| T1, 60 ciclos | 24,58 → 25,59 MiB | 273 fijos | 31/21 |
| BH1, reposo con periféricos | 36,72 MiB (0,000 %) | - | - |
| BH1, reposo sin periféricos | 35,96 MiB | - | - |
| BH1-B, isla 60 aperturas tras 120 de calentamiento | 31,02 → 31,04 MiB | 295 fijos | 16/10 |
| BH1-B, centros 60 aperturas | 29,33 → 29,39 MiB | 260 fijos | 8/8 |
| BH1-C, 2000 anillos con carga | GDI +0 | - | - |

La isla, activa por defecto, añade unos 2,2 MiB. El Dock solo ya está dentro del objetivo de
25-35 MiB; abrir el Centro o el Lanzador una vez deja el proceso en ~41,7 MiB hasta reiniciar.

## Fotograma del Dock

Banco `tools/Perf1Bench.cs`, 20 elementos, escala 1,8x, una corrida por caso, ruido de la máquina
±20 %. Fecha 2026-12-12, compilación `i4` (PERF4).

| Caso | p50 | p95 | máximo | fps |
|---|---:|---:|---:|---:|
| 1,8x · 100 % | 12,18 ms | 14,90 ms | 18,45 ms | 30,0 |
| 1,8x · 125 % | 17,97 ms | 19,98 ms | 22,57 ms | 25,8 |
| 2,5x · 125 % | 21,47 ms | 24,85 ms | 34,43 ms | 22,2 |
| 1,8x · 150 % | 22,86 ms | 32,00 ms | 33,77 ms | 20,8 |

Fases del fotograma a 1,8x/125 %: iconos 10,4 ms, presentación 3,8 ms, fondo 1,1 ms, limpiar 0,5 ms,
reloj + periféricos + texto 1,4 ms. Causa medida del coste de los iconos: GDI+ filtra siempre
(0,25 ms por icono a 56-84 px) aunque el tamaño de destino coincida con la caché; una copia 1:1
costaría 0,025 ms pero desplaza medio píxel y se descartó por aspecto. Detalle y palancas
descartadas en [`PERF4.md`](PERF4.md).

Meta 1,8x/125 %/20 elementos: p95 ≤ 16 ms y ningún fotograma > 24 ms. **No se alcanza**: p95
19,98 ms; el máximo sí queda por debajo de 24 ms en esa corrida. 150 % se reporta sin promesa.

## Isla dinámica

Banco de movimiento, 12/12/2026, compilación `4600350` (PERF3-C) y `i2` (PERF3-D). p95 por
transición, mediana de 5 series:

| Transición | p95 |
|---|---:|
| Expansión | 1,99 ms |
| Contracción | 1,02 ms |
| Panel derecho | 1,66 ms |
| Panel izquierdo | 1,50 ms |
| Carátula | 2,02 ms |

60 ciclos de cada transición: Private +0,49 / +0,03 / +0,00 MiB, handles -3 / +3 / +3, GDI/USER
25/18 → 25/19, sin temporizadores al terminar. Los límites conocidos (panel saliente congelado,
copia de 64 px como desenfoque y fantasma de 1,5 %) están en
[`DYNAMIC-ISLAND-MOTION.md`](DYNAMIC-ISLAND-MOTION.md).

Otras medidas de la Isla (README anterior; sin fecha ni compilación en el origen, se conservan tal
cual):

- Resorte a 125 % de DPI, 20 ciclos: Private 24,781 → 26,605 MiB, GDI/USER 23/13 sin cambio,
  handles 322 → 323.
- Cápsula apagada antes y después de otro encendido: 26,125 → 26,148 MiB, 330 handles.
- Clima (sin multimedia): fija 30,02 MiB / 558 handles / 0,097 % CPU; asomar 29,90 / 558 / 0,039 %;
  inteligente 29,95 / 564 / 0,039 %.
- Rueda y flechas, 20 ciclos: 24,105 → 24,734 MiB, 338 handles.
- 20 aperturas y cierres del panel: GDI/USER y handles sin cambios; Private +0,58 a +0,59 MiB.
- Parpadeo: 0,0054 % de CPU media del equipo en 3 tomas de 60 s (rango 0-0,0130 %, 8-10 parpadeos
  por toma).
- Tomas activas de 15 min: con Isla y sin BatteryHub 33,953 MiB, pendiente +0,00645 MiB/min, CPU
  0,020 %; con Isla y BatteryHub 34,539 MiB, pendiente +0,00462 MiB/min, CPU 0,039 %. Mismo
  entorno, 531 handles, 73 GDI, 36 USER, 8 hilos.
- Soak de 30 min (1920x1080, DPI 125 %, oscuro, Isla=0, BatteryHub=0): tras 5 min de
  calentamiento, Private 34,043 → 34,090 MiB (+0,047), GDI/USER/handles 63/32/532 de mediana.
- Prueba A1 (2 capturas/s): referencia 960x540 y captura directa 1512x840 dieron 31,91 y 31,59 MiB
  y 0,332 % y 0,059 % de CPU; 60 ciclos con handles 334 → 323.
- Prueba I8: esperas de contracción de 1/5/60 s medidas 1,031/5,017/60,002 s; sin temporizadores
  tras 60 ciclos.
- C3 (cristal del Centro): intensidad 65, desenfoque 35; la luminancia conservó 46,3 % (gris),
  65,4 % (claro) y 49,4 % (color); contraste 18,13:1, 17,17:1 y 16,96:1.

## Finder

Medición con 2.100 archivos, misma carpeta y un proceso de prueba WinForms nuevo por serie, escala
1,25, tema claro. Medianas de tres series (antes de abrir / tras el primer cierre / tras 20 ciclos,
MiB):

| Versión | Vista de lista | Vista de iconos |
|---|---|---|
| `238e6f0` | 19,43 / 37,76 / 41,04 | 19,42 / 37,89 / 41,53 |
| `0ee1159` | 19,47 / 31,13 / 35,79 | 19,34 / 30,75 / 35,51 |

Criterio: no superar al Finder anterior en más de 2 MiB al primer cierre. Columnas, galería,
búsqueda avanzada y etiquetas no tenían equivalente en la base. En oscuro, el filtro por etiquetas
pasó de 20 a 23 objetos USER y de 561 a 575 handles entre el primer cierre y el ciclo 20. Hay
crecimiento residual al abrir o buscar repetidamente: **NO VERIFICADO** como fuga.

## Lanzador

- Catálogo L3-C3: primeras apps en 70,34 ms, catálogo completo en 414,52 ms; reapertura caliente
  58,67 ms (mediana de 10). C2: primer contenido 57,30 ms, catálogo 417,26 ms, reapertura 58,56 ms.
- Reposo con el lanzador cerrado (L2b-final, 3x60 s, `tools/medir.ps1`): 35,20 MiB Private,
  0,039 % CPU, 591 handles.
- Reposo final L4: 30,66 MiB, 0,042 % CPU, 529 handles, GDI/USER 57/26.
- 60 aperturas con búsqueda: 31,57 → 32,36 MiB en la primera serie; 60 cierres con vidrio:
  29,32 frente a 29,34 MiB.

## Centro de Control

- Reposo con el Centro cerrado (C4): 30,34 MiB Private (-0,38 frente a L5), 0,049 % CPU.
- 60 cierres tras abrirlo: +0,95 MiB y 560 handles desde el ciclo 25.
- Ajustes e isla al 125 %, 60 ciclos: Ajustes +2,32 MiB, isla +0,75 MiB, GDI estable.

## Correcciones y límites

- Las cifras de "~34 MB y CPU casi nula" del README anterior mezclaban estados: el Dock solo mide
  33,77 MiB, con Isla 35,95 MiB y tras abrir Centro/Lanzador 41,7 MiB. Aquí se dan las tres.
- Los fotogramas del Dock se miden con el banco en un proceso de prueba; el escritorio real puede
  variar. **NO VERIFICADO**: 144 Hz, multimonitor, DPI distinto de 100/125/150, pantalla completa
  exclusiva y Windows 10.
