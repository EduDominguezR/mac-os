# PERF4: fluidez del Dock, reposo y medicion en uso real

Base: `5daea10` (HEAD antes de PERF4). Binarios de prueba en `%TEMP%\opencode\PERF4`. Solo se
conservo el diagnostico de fotogramas; ninguna palanca de rendimiento paso las dos pruebas
(mejora del p50 y aspecto). Se documenta lo medido y los parches quedan en `parches\`.

## Por que los iconos cuestan 5-14 ms

Instrumentacion bajo `#if PERF_TEST` (`DockForm.DrawIcon`, modo `MACDOCK_TEST_PERF1=1` +
`MACDOCK_TEST_PERF1_MODE=icons`). Reposo = lupa quieta; movimiento = barrido.

| Caso | DrawImage/frame | Aciertos | Fallos | Tam. exacto | Formato cache | Paso | Bytes |
|---|---:|---:|---:|---:|---|---:|---:|
| 1,8x 100 % 20 iconos | 18,0 | 2 674 | 566 | 79 % | `Format32bppArgb` | 56 | 12 544 |
| 1,8x 125 % 20 | 18,0 | 2 664 | 576 | 79 % | `Format32bppArgb` | 68 | 18 496 |
| 1,8x 150 % 20 | 18,0 | 2 678 | 562 | 79 % | `Format32bppArgb` | 84 | 28 224 |
| 2,5x 125 % 20 | 18,0 | 2 644 | 596 | 79 % | `Format32bppArgb` | 80 | 25 600 |

Los aciertos/fallos son de 180 fotogramas de barrido: unos 3,1 fallos por fotograma (la lupa cruza
un escalon de 4 px de la cache). En reposo: 1 074 aciertos y 6 fallos en 60 fotogramas.

Coste por icono (ms):

| Caso | Reposo p50/p95/max | Movimiento p50/p95/max |
|---|---|---|
| 1,8x 100 % | 0,202 / 0,602 / 0,692 | 0,226 / 2,001 / 3,873 |
| 1,8x 125 % | 0,320 / 0,945 / 1,753 | 0,314 / 2,427 / 3,279 |
| 1,8x 150 % | 0,449 / 1,388 / 2,185 | 0,450 / 3,009 / 5,017 |
| 2,5x 125 % | 0,320 / 1,898 / 3,153 | 0,427 / 4,313 / 7,758 |

Micro-banco sobre un lienzo de 1200x140 con iconos de 56 px (500 copias, mismo estado de GDI+ que
el fotograma): `DrawImage` con el rectangulo y modos por llamada 0,2512 ms; sin cambiar los modos
0,2533; copia 1:1 (`DrawImageUnscaled`) 0,0248; origen `Format32bppPArgb` 0,2518.

Conclusion medida: el coste no esta en los cambios de estado ni en el formato del bitmap, sino en
que GDI+ **filtra siempre** (bilineal) aunque el tamano de destino sea igual al de la cache: 0,25 ms
por icono, 10 veces mas que una copia 1:1. Los picos de 2-8 ms son las reconstrucciones de cache.

## Palancas evaluadas

Mediana de 3 series alternando A y B en procesos separados (A,B,A,B,A,B), mismo binario
instrumentado para A y B, solo 4 casos, 20 iconos. Ruido de la maquina: +-20 %.

### (a) Cache en PArgb: descartada

| Caso | p50 A | p50 B (PArgb) | Iconos A | Iconos B |
|---|---:|---:|---:|---:|
| 1,8x 100 % | 13,34 | 13,45 | 8,82 | 8,56 |
| 1,8x 125 % | 17,65 | 17,58 | 10,96 | 10,61 |
| 1,8x 150 % | 23,86 | 23,83 | 16,26 | 14,67 |
| 2,5x 125 % | 22,36 | 22,25 | 15,04 | 14,17 |

El p50 del fotograma no cambia (dentro del ruido); los iconos bajan 3-10 %. No alcanza el 10 %
exigido. Revertido sin commit.

### (b) Copia 1:1 cuando el tamano coincide: descartada por aspecto

Mediana de 3 series alternadas:

| Caso | p50 A | p50 B | Iconos A | Iconos B |
|---|---:|---:|---:|---:|
| 1,8x 100 % | 12,05 | 10,97 | 7,31 | 5,84 |
| 1,8x 125 % | 17,99 | 15,43 | 11,05 | 8,40 |
| 1,8x 150 % | 23,53 | 19,08 | 14,78 | 9,99 |
| 2,5x 125 % | 21,75 | 21,10 | 14,49 | 12,74 |

Mejora real (hasta -19 % de fotograma, -32 % de iconos), pero `DrawImageUnscaled` solo acepta
posicion entera: los iconos se desplazan hasta 0,5 px. Aspecto contra HEAD: **1 194 435 px
distintos, delta 221**, muy por encima de 6 468 / 78. Revertido; parche en
`parches\b-blit-1a1.diff`.

### (c) Tira cacheada de los iconos fuera de la lupa: no implementada

La medicion de (b) demuestra que dibujar contenido precompuesto en posicion entera desplaza los
iconos el mismo medio pixel y cuesta ~1,2 M px. Ademas la tira habria que reconstruirla en cada
fotograma de barrido, porque el ancho total cambia con la lupa y todos los iconos se desplazan. No
hay ganancia que no pague aspecto.

### (d) Escala de la lupa en pasos de 4 px durante el movimiento: descartada

| Caso | p50 A | p50 B | p95 A | p95 B |
|---|---:|---:|---:|---:|
| 1,8x 100 % | 12,30 | 12,23 | 17,35 | 14,63 |
| 1,8x 125 % | 17,85 | 18,25 | 23,52 | 22,74 |
| 1,8x 150 % | 23,00 | 22,79 | 36,10 | 32,44 |
| 2,5x 125 % | 21,45 | 21,60 | 27,07 | 28,59 |

El p50 no mejora; el p95 baja en dos casos y sube en otro (ruido). Aspecto: la lupa quieta cambia
54 337-110 878 px (delta 255) porque el ultimo diseno queda con tamanos redondeados; el movimiento,
211-415 px pero **delta 224**. No cumple el limite de delta. Parche en
`parches\d-escala-4px.diff` y copia del archivo en `parches\Dock.d-escala-4px.cs`.

### (e) Area sucia o copia mas baja: no intentada

El barrido repinta casi toda la barra (los iconos se desplazan), asi que `prcDirty` no reduciria el
p50; encoger la copia cambia el tamano de la ventana y el area de raton. Sin medida que lo
justifique, no se toca.

## Aspecto

24 PNG (100/125/150 %, claro/oscuro, reposo/lupa/tooltip/movimiento) de la compilacion final contra
HEAD: **7 026 px distintos, delta maximo 224**. El control A contra A (mismo binario, dos corridas)
da exactamente **7 026 px y delta 224**: todo es el reloj. Cero pixeles estructurales.

## Diagnostico de fotogramas (nuevo)

Con `Diagnostico=1` cada fotograma deja su coste en un anillo fijo de 512 `double`; al cerrar y cada
5 minutos se vuelca una linea al registro: p50, p95, maximo, cuantos superan 16 y 24 ms, escala y
DPI. Con `Diagnostico=0` solo queda una comprobacion booleana: no hay `Stopwatch` ni anillo.

Medido (`MACDOCK_TEST_PERF1_MODE=diag`, misma escena en reposo): sin bandera p50 12,75 ms, con
bandera 12,73-12,75 ms; anillo con 0 muestras apagada y lleno encendida. Linea real del registro:

```
Fotogramas (prueba): n=512 p50=12.72 p95=13.59 max=15.58 ms; >16=0 >24=0; escala=1.25 dpi=120
```

## Reposo por componente

Proceso aislado, config por defecto menos los extras; cada fila suma el componente y mide 3x60 s
(mediana) con el bucle de mensajes real:

| Componente | Private | Delta | Handles | GDI/USER |
|---|---:|---:|---:|---|
| Base (Dock) | 33,77 MiB | - | 491 | 57/24 |
| + Isla | 35,95 | +2,18 | 491 | 65/29 |
| + Perifericos (Dock/Isla) | 36,04 | +0,09 | 490 | 65/30 |
| + Centro (abierto y cerrado) | 40,20 | +4,16 | 632 | 70/38 |
| + Lanzador (abierto y cerrado) | 41,67 | +1,47 | 680 | 76/38 |
| + Vista previa (activada) | 41,70 | +0,03 | 674 | 76/38 |

Lectura: el Dock solo ya cabe en 33,77 MiB. La Isla, que viene activada por defecto, es lo unico
que empuja el reposo a ~36 MiB. Centro y Lanzador no cuestan en reposo mientras no se abran, pero
**retienen 4,2 y 1,5 MiB tras cerrarse** (y 142/48 handles). No se toco: liberar esas caches exige
saber que comparten con el Dock y el usuario debe decidir si compensa. Quitar la Isla por defecto
tampoco es una decision tecnica.

## Metas

Bench de 20 elementos, una corrida (ruido +-20 %):

| Caso | p50 | p95 | max | fps | p95 meta |
|---|---:|---:|---:|---:|---|
| 1,8x - 100 % | 12,18 | 14,90 | 18,45 | 30,0 | - |
| 1,8x - 125 % | 17,97 | 19,98 | 22,57 | 25,8 | <= 16: NO |
| 2,5x - 125 % | 21,47 | 24,85 | 34,43 | 22,2 | reportado |
| 1,8x - 150 % | 22,86 | 32,00 | 33,77 | 20,8 | reportado |

1,8x/125 %: ningun fotograma supera 24 ms, pero el p95 queda en 20 ms. Lo limitan los iconos
(10,4 ms: 18 x ~0,25 ms de filtro GDI+ mas ~3 reconstrucciones de cache) y la presentacion (3,8 ms).
1,8x/150 %: p95 32 ms; los iconos suben a 13,9 y la presentacion a 4,3. Sin cambiar el aspecto no se
encontro una palanca que baje el p50 un 10 %.

## Regresion (compilacion `i4`, misma que B)

| Prueba | Resultado |
|---|---|
| `T1` | SUPERADA. 60 ciclos: Private 25,77 MiB, 273 handles, GDI/USER 31/21 |
| `BH1` | SUPERADA. Reposo +0,73 MiB y +0,000 pp |
| `BH1-B` | SUPERADA al segundo intento. El primero fallo solo por CPU: una ventana de 60 s marco 0,306 % con isla; la repeticion dio 0,000 %. Isla 60 aperturas +0,02 MiB, handles 295 fijos |
| `BH1-C` | SUPERADA. 40 filas; 2000 anillos con carga, 35 pinceles, 11 creaciones, GDI +0 |
| `BH1-R` | SUPERADA |
| SlowTick | OK. Maximo por tarea 6,5 ms en 179 llamadas (reintento AUMID) |
| Movimiento de la Isla | OK. Sin timers al terminar |
| Banco de fotograma | 8 casos sin cambios respecto a HEAD (ver tabla de metas) |
| Handles/GDI | Planos en las pruebas de 60 ciclos; sin GDI nuevo en 2000 anillos |

## Dos binarios para el usuario

Sin defines de prueba, mismo compilador y parametros que `build.ps1`, escaneados con Defender
(sin amenazas):

| Binario | Bytes | SHA-256 |
|---|---:|---|
| `AB\A\MacDock.exe` (HEAD `5daea10`) | 1 058 816 | `D6E5DEB7608A29E57E25CD5B7BACC274ACF0442B963CF04BB36B11B971E8A200` |
| `AB\B\MacDock.exe` (tras PERF4) | 1 060 352 | `01D70F4530B3B6573446B849700E0B968C9752E9E12E961154F62C324E6AD254` |

Rutas: `%TEMP%\opencode\PERF4\AB\A\MacDock.exe` y `...\AB\B\MacDock.exe`. Probar uno a la vez,
con `--datos` en una carpeta aislada: barrido de lupa lento y rapido, raton quieto sobre un icono,
rebote al abrir una app, 125 % y 150 %.

## NO VERIFICADO

- 144 Hz, multimonitor, escritorio real, clics y rueda fisicos, Windows 10.
- El binario release B no se ejecuto; la regresion es de la compilacion instrumentada del mismo
  codigo.
- El registro de Diagnostico en uso real (hace falta que el usuario lo deje abierto 5 minutos).
- Que Centro/Lanzador puedan soltar sus caches sin romper nada.
