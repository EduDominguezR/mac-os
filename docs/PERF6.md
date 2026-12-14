# PERF6: decision C, validacion de la Isla y rendimiento de RC2

Base `0351932`. Compilaciones de prueba en `%TEMP%\opencode\RC2\bin\i1` (mismo `csc` y
parametros que `build.ps1`, defines `L1_TEST,PERF_TEST`). Nada se ejecuto desde `dist\` ni se
regenero el paquete.

## 1. Variante C: KEEP_A

El usuario decidio **KEEP_A**: no se aplica la variante C de copia 1:1 de iconos y **no se
cambia ningun archivo de `src\`**. El parche y los binarios A/C siguen en `%TEMP%\opencode\PERF5`
para consulta; el candidato RC2 se construye sobre el codigo actual (A).

La memoria retenida tras cerrar Centro y Lanzador queda cerrada: es heap del CLR y pools
COM/Shell del sistema, no caches propias (detalle en `docs/PERF5.md`, seccion 2).

## 2. Isla dinamica: auditoria por fotogramas

Prueba nueva `MACDOCK_TEST_ISLA_AUDIT=1` (`tools\DryRun.cs`, solo `PERF_TEST`). No escribe PNG ni
deja archivos: pide un fotograma cada ~16 ms (26 ms reales en esta maquina), guarda la geometria
y cuenta los pixeles opacos dentro de la capsula; un fotograma sin contenido o con tamano fuera
del rango compacto/expandido es un fallo. El panel saliente se vigila con el checksum de la
imagen congelada (`panelFade`). Ejecucion: `%TEMP%\opencode\RC2\runs\i2-AUDIT.txt`.

| Secuencia | Fotogramas | Ancho visto (objetivo) | Sobrepaso | Centro | Tamano fuera | Sin contenido |
|---|---:|---|---:|---:|---:|---:|
| Compacto -> expandido | 17 | 238,3-355,0 (212-350) | +5,0 px / 3,6 % | +-0,1 px | 0 | 0 |
| Expandido -> compacto | 18 | 206,8-317,5 (212-350) | -5,2 px / 3,8 % | +-0,1 px | 0 | 0 |
| Expansion interrumpida | 24 | 207,1-347,8 (212-350) | -4,9 px / 3,5 % | +-0,1 px | 0 | 0 |
| Contracciones rapidas (8 cambios) | 42 | 208,7-322,1 (212-350) | -3,3 px / 2,4 % | +-0,1 px | 0 | 0 |
| Panel cambiado durante la expansion | 17 | 240,6-355,2 (212-350) | +5,2 px / 3,8 % | +-0,1 px | 0 | 0 |
| Posicion desplazada (+96,+32) | 17 | 236,6-355,4 (212-350) | +5,4 px / 3,9 % | +-0,1 px | 0 | 0 |

El sobrepaso medido (3-4 %) queda por debajo del limite declarado del motor: +6 % de ancho en
`MotionShape` y ~5,4 % teorico del resorte (amortiguacion 31, rigidez 520). No hay fotogramas
vacios, ni saltos de tamano, ni deriva del centro; la posicion personalizada conserva el centro
de la capsula compacta.

Resto de la auditoria, todo correcto:

- Ocultar en mitad de la expansion: la Isla queda invisible, compacta y sin movimiento ni
  superficie expandida; al recuperarla vuelve compacta y quieta.
- Cambio de panel: el panel entrante se dibuja desde el primer fotograma; el saliente vive
  247 ms en 6 fotogramas y su checksum no cambia en ninguno (copia congelada, no un segundo
  panel vivo). Dentro de la ventana de 240 ms + un fotograma.
- Musica: 20 actualizaciones de pista en 326 ms sin error; el ecualizador existe al sonar y
  desaparece al parar.
- Mensajes: pulsacion, flecha, rueda, Escape (la Isla no procesa teclado: no cambia estado) y 8
  cambios de panel encolados que terminan en un solo fundido.
- Arrastre: captura, desplazamiento y estado limpio al soltar (sin `Place`).
- Movimiento reducido y animaciones apagadas: estado final inmediato, sin timers.
- Al terminar no queda ningun `Timer` activo ni superficie temporal (`panelFade`,
  `animatedCover`, `sharpCover`).

## 3. Isla: coste por fotograma y 60 ciclos

`MACDOCK_TEST_ISLA_MOTION=1` (`runs\i2-MOTION.txt`), mediana de 5 series:

| Caso | p50 | p95 | max |
|---|---:|---:|---:|
| Expansion | 1,00 ms | 3,38 | 4,49 |
| Contraccion | 0,57 ms | 2,49 | 3,27 |
| Panel derecha | 1,37 ms | 2,84 | 3,18 |
| Panel izquierda | 1,43 ms | 2,79 | 3,71 |
| Caratula | 1,91 ms | 3,64 | 4,18 |

Sesenta ciclos de cada operacion (muestras cada 10 ciclos): expandir/contraer Private
25,05 -> 27,81 MiB con +0,44 MiB en el tramo 30-60 y handles -3; cambio de panel +0,05 MiB y
+3 handles; cambio de caratula +0,16 MiB y -11 handles. GDI/USER plano (25/18 -> 25/18-19).
Ningun tramo crece de forma lineal: no hay fuga.

## 4. Siete estados con ventanas de 180 s

Prueba `MACDOCK_TEST_PERF6=1` (`runs\perf6.txt`): tres ventanas de 180 s por estado, CPU del
proceso con `GetProcessTimes` (una marca de 15,625 ms = 0,009 % de un nucleo en 180 s) y
Private/Working Set/handles/GDI/USER al cerrar cada ventana. El proceso usa `--datos` aislado y
la ventana del Dock esta visible. Valores: mediana de las tres ventanas. La tanda se hizo con la
compilacion `i1`; el codigo de producto es identico al `i2` (solo cambio el banco de pruebas).

| Estado | Private | Working Set | CPU (% de un nucleo) | Handles | GDI/USER |
|---|---:|---:|---:|---:|---|
| Dock en reposo | 36,53 MiB | 40,10 MiB | 0,0954 % | 482 | 57/24 |
| Isla compacta | 36,74 MiB | 38,70 MiB | 0,0521 % | 482 | 65/28 |
| Isla expandida (musica sonando) | 37,45 MiB | 39,88 MiB | 0,7630 % | 477 | 67/28 |
| Perifericos en Dock e Isla | 37,60 MiB | 40,54 MiB | 0,0955 % | 477 | 67/28 |
| Centro de Control abierto | 40,28 MiB | 58,63 MiB | 0,0694 % | 598 | 78/39 |
| Lanzador abierto | 44,72 MiB | 57,75 MiB | 0,1041 % | 730 | 86/42 |
| Lupa en barrido continuo | 46,77 MiB | 63,90 MiB | 34,4859 % | 728 | 68/32 |

Lectura:

- El Dock en reposo sube 3,8 MiB en los primeros seis minutos (32,90 -> 36,68) y despues queda
  plano (36,68 / 36,53). Sube y se estabiliza, no crece de forma lineal: no es fuga.
- La Isla compacta anade ~0,2 MiB y 8 objetos GDI al Dock. La expandida anade 0,7 MiB mas y su
  CPU (0,76 %) es el ecualizador: redibuja a 33 ms mientras hay reproduccion; parada la musica
  desaparece el timer.
- Los perifericos (Dock e Isla) anaden 0,15 MiB; el Centro +2,7 MiB y +121 handles; el Lanzador
  +4,4 MiB y +248 handles (catalogo). Lo retenido tras cerrarlos ya se midio en `docs\PERF5.md`.
- La lupa es el unico estado que trabaja de verdad: 16 220 fotogramas en 540 s (~30 fps) y 34,5 %
  de un nucleo, coherente con el coste por fotograma del banco (10,7-28,3 ms).
- La primera ventana del Lanzador (0,338 %) incluye la construccion del catalogo; las siguientes
  son 0,087 % y 0,104 %. El Working Set solo se registra como dato.

## 5. Regresion completa (compilacion `i2`)

| Prueba | Resultado |
|---|---|
| T1 | SUPERADA. 60 ciclos: Private 25,41 MiB, 273 handles, GDI/USER 31/21 |
| BH1 | SUPERADA. Reposo con perifericos 36,70 MiB / 0,156 %; sin 35,89 / 0,156 %: +0,80 MiB y +0,000 pp. Popup 60 aperturas +0,01 MiB; conexiones planas |
| BH1-B | SUPERADA. Isla 60 aperturas +0,02 MiB; 60 Centros +0,00 MiB. Reposo 35,82 / 35,48 MiB y diferencia -0,100 pp |
| BH1-C | SUPERADA. 40 filas, 19 visibles; 2000 anillos con carga, GDI +0 |
| BH1-R | SUPERADA. Tres anillos, resumen +N, orden estable |
| SlowTick | OK. Reloj de texto 23,373 ms en 180 llamadas; perifericos 0,205; AUMID 8,622 |
| Auditoria de la Isla | OK (seccion 2) |
| Movimiento de la Isla | OK. p95 <= 3,64 ms; sin timers al terminar |
| Banco de fotograma | 8 casos: p50 9,2-23,0 ms; p95 11,9-31,9; iconos 5,2-14,0; presentar 1,9-4,3 |
| 60 ciclos | Expandir/contraer, panel y caratula: sin fuga (seccion 3) |

El banco queda en el mismo rango que PERF5 (p50 8,7-23,1 ms), sin cambios de codigo de producto.

### El umbral de CPU de BH1

BH1 comparaba el reposo con **0,02 pp**, pero medía la mediana de 12 ventanas de 5 s. Con el reloj
de 15,625 ms, una sola marca en 5 s ya son 0,3125 pp: el umbral esta por debajo de la
cuantizacion y la mediana se sesga a "1 marca" aunque la media sea menor. Fallo dos veces con
0,309 y 0,306 pp (siempre 1-2 marcas) y la memoria paso (+0,25 y +0,80 MiB).

Se corrigio la prueba, no el producto: `RestWindow` mide 3 ventanas de 60 s (cuantizacion
0,026 pp) y el limite pasa a 0,1 pp, el que fija la regla de medida. Con ese estimador BH1 da
+0,000 pp y BH1-B -0,100 pp. El mismo patron lo usan ahora PERF4-MEM y BH1-B.

## NO VERIFICADO

- El aspecto en el escritorio real: las secuencias de la auditoria usan la superficie de la
  ventana, no el compositor ni un monitor fisico a 144 Hz.
- Teclado real y accesibilidad (lector de pantalla, alto contraste) sobre la Isla.
- Las ventanas de 180 s se miden con el proceso en primer plano pero sin interaccion del usuario.
