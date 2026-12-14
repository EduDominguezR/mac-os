# CC2: tema neutro en Capsulas

Base `4d93056`. Compilacion de prueba en `%TEMP%\opencode\CC2\bin\new` con el mismo `csc` y
parametros que `build.ps1` (defines `L1_TEST,PERF_TEST`). No se regenero `dist\` ni `Releases\`,
no se ejecuto nada desde la instalacion del usuario y no se toco Liquid Glass: el ajuste, el
codigo de captura/desenfoque, el cristal y sus dos deslizadores quedan intactos.

El estilo «Capsulas» ya no usa el tinte azul/verde: el relleno, el borde, las baldosas de los
deslizadores, el circulo de estado activo, la tinta y los iconos son neutros y siguen el tema
claro/oscuro que ya calcula `ControlCenter` (`light`, con `SwitchCenterTheme` y la vista previa de
Ajustes). No se anadieron ajustes, claves, temporizadores ni sondeos del registro.

## 1. Fuentes de color revisadas

Todo el color de Capsulas estaba escrito a mano en `src\ControlCenterCapsules.cs`; el unico
color del cajon de dispositivos especifico de Capsulas estaba en `src\DeviceDrawer.cs` (rama
`glass != null`). Se cambiaron solo esos valores.

| Elemento | Antes (claro / oscuro) | Ahora (claro / oscuro) |
|---|---|---|
| Relleno de capsula | (218,255,250)->(199,235,243) / (9,41,47)->(7,28,43) | (255,255,255)->(241,241,244) / (26,26,28)->(14,14,16) |
| Capsula activa | (203,241,255)->(196,226,252) / (12,42,59)->(8,33,71) | (252,252,253)->(236,236,239) / (36,36,39)->(24,24,27) |
| Capsula deshabilitada | (229,246,249)->(214,232,236) / (26,39,49)->(20,32,43) | (248,248,250)->(238,238,241) / (34,34,37)->(28,28,31) |
| Borde | (204,248,255) alpha 124+ / (94,194,225) alpha 102+ | (118,118,126) alpha 112+ / blanco alpha 92+ |
| Brillo y reflejo | (218,255,253) | blanco |
| Sombra / pulsado | (0,13,27) 26-57 / (0,15,32) 10-28 | negro 20-38 / negro 14-30 |
| Baldosa del deslizador | (0,92,193)->(0,60,151) / (2,77,177)->(1,39,117) | (247,247,249)->(234,234,237) / (32,32,35)->(21,21,24) |
| Pista del deslizador | (2,19,65) alpha 114/134 | negro alpha 52 / blanco alpha 56 |
| Relleno del deslizador | (99,211,255) | (38,38,42) / (236,236,240) |
| Pulgar | blanco | blanco en claro / (24,24,28) en oscuro |
| Circulo activo (Wi-Fi, Bluetooth) | azul (0,91,186) | (30,30,34) en claro / (238,238,242) en oscuro |
| Icono sobre circulo activo | blanco | blanco en claro / (20,20,22) en oscuro |
| Tinta principal | (11,34,46) / (245,252,255) | (24,24,28) / (242,242,246) |
| Subtexto | (22,44,54) / (226,241,247) | (92,92,100) / (178,178,186) |
| Discos inactivos | (240,255,255) alpha 162 / (108,188,216) alpha 85 | negro alpha 30 / blanco alpha 85 |
| Iconos de transporte y salida de audio | azul (4,87,176) al activo | relleno invertido (30,30,34) / (238,238,242) |
| Chip activo del cajon | azul (33,126,227) alpha 32/51 | (24,24,27) alpha 32 / (244,244,247) alpha 51 |
| Velo del cajon | (245,248,252) / (18,25,34) | (250,250,252) / (24,24,27) |
| Texto secundario del cajon | (45,55,66) / (226,241,247) | (92,92,100) / (178,178,186) |
| Cristal encendido | velo azul (170,214,255) en activo y deslizador | velo blanco, igual que la capsula normal |

El estado activo ya no depende del color: el disco invertido (oscuro en claro, claro en oscuro)
mas el texto de estado («Activado», «Desactivado») que ya existia. El acento del sistema no se
usa en Capsulas. El disco invertido y el pulgar conservan contraste aunque el cristal muestre un
fondo opuesto.

No se tocaron los colores compartidos `CardBg`, `CardBorder`, `FgCol`, `SubCol`, `OffCol`,
`HoverCol` ni `Ui.Accent`, ni el estilo Clasico, el Dock, la Isla, Finder o el Lanzador. En el
cajon, el lapiz de seleccion sigue usando `Ui.Accent` para el estilo Clasico; Capsulas ya usaba
la tinta neutra y sigue igual.

## 2. Croma (canal maximo menos minimo)

Prueba `MACDOCK_TEST_CC2=1`: 2 temas x 2 modos x 3 escalas (100/125/150) x 7 estados (reposo,
hover, pulsado, foco, deshabilitado, edicion y cajon abierto), 84 renders. Se cuentan los pixeles
de capsulas, deslizadores e iconos (sin caratula) con diferencia maxima de canal > 12.

| Tema / modo | Antes | Ahora |
|---|---:|---:|
| Claro, cristal apagado | 3 503 628 px (max 186) | **0 px** (max 9) |
| Oscuro, cristal apagado | 3 466 361 px (max 186) | **0 px** (max 11) |
| Claro, cristal encendido (fondo neutro de prueba) | 1 110 568 px | **0 px** (max 9) |
| Oscuro, cristal encendido (fondo neutro de prueba) | 787 206 px | **0 px** (max 11) |

Con cristal encendido sobre el fondo sintetico teal de la vista previa (el cielo de
`SampleCapsuleBackdrop`, que no se toco) quedan 103 716 / 103 649 px con color: son del fondo
desenfocado, no de la capsula. El maximo de 9-11 px en modo plano viene del fondo de ventana
(236,236,242) y del suavizado, dentro del limite de 12.

## 3. Contraste medido en pixeles

Medido sobre el render a 100 %, pixeles reales: tinta contra relleno en texto y halo, disco
activo contra capsula, relleno contra pista y pulgar contra relleno. Minimos WCAG: texto 4,5:1;
componentes 3:1.

| Tema / modo | Titulo | Subtexto | Icono | Disco | Baldosa | Icono desl. | Relleno/pista | Pulgar/relleno |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Claro, plano, antes | 12,82 | 11,35 | 6,55 | 2,62 | 9,18 | 5,89 | 7,47 | 1,71 |
| Claro, plano, ahora | 15,70 | 5,88 | 16,61 | 5,12 | 15,83 | 15,83 | 7,70 | 15,07 |
| Oscuro, plano, antes | 15,45 | 13,86 | 15,09 | 4,54 | 12,45 | 8,14 | 9,32 | 1,71 |
| Oscuro, plano, ahora | 15,71 | 8,33 | 15,90 | 7,43 | 15,39 | 13,34 | 7,61 | 15,02 |
| Claro, cristal, antes | 17,86 | 17,86 | 6,55 | 3,02 | 1,87 | 1,15 | 1,95 | 1,71 |
| Claro, cristal, ahora | 18,54 | 18,54 | 16,61 | 5,63 | 17,93 | 17,93 | 8,75 | 15,07 |
| Oscuro, cristal, antes | 17,44 | 17,44 | 10,30 | 3,14 | 12,67 | 9,35 | 8,78 | 1,71 |
| Oscuro, cristal, ahora | 17,07 | 17,07 | 15,90 | 4,46 | 10,04 | 8,59 | 4,66 | 15,02 |

En cristal, el texto se mide contra el halo (metodo C3). El subtexto claro baja de 11,35 a 5,88
porque ahora es gris neutro en vez de casi negro, y sigue por encima de 4,5. Baldosa e icono del
deslizador suben de 1,15-1,87 a 8,59-17,93 al usar tinta segun el tono del fondo. El texto
secundario del cajon queda en 6,4:1 (claro) y 6,1:1 (oscuro) calculado sobre su fondo, y el
contorno de foco del cajon usa la tinta (15:1). Capsulas no dibuja anillo de foco propio: el
foco de teclado vive en el cajon de dispositivos.

## 4. Capa de cristal

La capa de fondo del cristal (`glassSharp` capturado y `glassBlur` desenfocado) es identica
byte a byte antes y despues; solo cambia el tinte dibujado encima, que es lo que pide la tarea:

| Tema | SHA-256 de `glassBlur` (antes = despues) |
|---|---|
| Claro | `0A8D421179D94B49A63202FBDD6B218145A82D1E357FE008A64E39D30A01B7A6` |
| Oscuro | `E68E05A124EADDA0AE8427CEA39B5983AD694AB073C084F10711C044FA570C99` |

`glassSharp` tambien coincide (`3E2622FD…8A36A` y `1C1A64B8…E28F`). No se modifico
`BlurGlassInto`, `GlassVibrance`, `GlassVeil`, la captura ni los deslizadores de intensidad y
desenfoque. Los pixeles visibles de la capsula cambian por el tinte neutro, no por el cristal.

## 5. Vista previa de Ajustes

`CreateSettingsPreview` usa la misma clase, asi que la vista previa ya muestra la paleta nueva.
El render completo de la vista previa (330x440) da **0 px** con color en claro y oscuro con el
cristal apagado (antes 85 364 y 84 576). Con cristal encendido el color restante es el cielo
sintetico del fondo de prueba.

## 6. Regresion

| Prueba | Resultado |
|---|---|
| T1 | SUPERADA. 60 ciclos: Private 25,49 MiB, 273 handles, GDI/USER 31/21 |
| BH1 | SUPERADA. Reposo con perifericos 36,87 MiB / 0,104 %; sin 36,07 / 0,130 %: +0,80 MiB y -0,026 pp |
| BH1-B | SUPERADA. Reposo con isla 35,94 / 0,052 %, sin isla 35,77 / 0,130 %. Isla 60 aperturas +0,02 MiB; 60 Centros +0,00 MiB |
| BH1-C | SUPERADA. 40 filas, 19 visibles; 2000 anillos, GDI +0 |
| BH1-R | SUPERADA. Tres anillos, resumen +N, orden estable |
| SlowTick | OK. 180 llamadas: reloj de texto 18,385 ms, perifericos 0,106, AUMID 10,544 |
| Movimiento de la Isla | OK. p95 <= 2,07 ms; sin timers al terminar |
| 60 aperturas del Centro (clasico + capsulas) | Private 29,18 -> 29,31 MiB, tramo final +0,00 MiB, handles 260 -> 260; cajon p95 3,191 ms (limite 8) |
| Captura de la Isla | 24 PNG, pintura p95 1,164 ms (limite 8) |

El coste de abrir el Centro y pintar el cajon queda igual: el p95 de BH1-B salio 3,191 y 3,352 ms
en dos pasadas (2,130 ms en PERF6), pero la medida A/B del mismo banco en la misma sesion da
p50 2,734 / p95 3,158 ms en la base y p50 2,736 / p95 3,203 ms en el binario nuevo (claro), y
p50 2,727 / p95 3,203 en oscuro. La diferencia es <= 0,05 ms, asi que el valor de BH1-B depende
de la carga del sistema, no de la paleta. Sin fugas: tramo final +0,00 MiB y handles planos. T1
queda en 25,49 MiB (25,41 en PERF6) y 273 handles.

### Siete estados con ventanas de 180 s

`MACDOCK_TEST_PERF6=1`, tres ventanas de 180 s por estado (mediana), compilacion nueva:

| Estado | Private | CPU (% de un nucleo) | Handles | Referencia PERF6 |
|---|---:|---:|---:|---:|
| Dock en reposo | 32,69 MiB | 0,0868 % | 486 | 36,53 / 0,095 % |
| Isla compacta | 34,33 | 0,0694 | 485 | 36,74 / 0,052 |
| Isla expandida | 34,90 | 0,5901 | 485 | 37,45 / 0,763 |
| Perifericos | 34,98 | 0,0608 | 485 | 37,60 / 0,096 |
| Centro de Control | 39,34 | 0,0521 | 646 | 40,28 / 0,069 |
| Lanzador | 43,29 | 0,1041 | 725 | 44,72 / 0,104 |
| Lupa (barrido) | 46,50 | 30,5949 | 727 | 46,77 / 34,49 |

Los siete estados quedan iguales o por debajo de la referencia. La lupa hizo 16 234 fotogramas en
540,1 s (~30 fps), frente a 16 220 en PERF6. No hay fugas: Private estable y handles planos.

## 7. Captura

`docs\img\centro-capsulas.png` regenerada con la paleta nueva: 290x500 px (escala 100 %), 39 078
bytes, tema claro, cristal apagado, sin datos personales. No habia variantes clara/oscura.

## 8. NO VERIFICADO

- Escritorio real con el fondo real bajo cristal: la prueba usa un fondo sintetico neutro.
- Windows 10 y temas de alto contraste (el codigo conserva las ramas de alto contraste sin tocar).
- Multi-monitor y cambios de DPI en caliente.
- El binario release de `dist\`: solo se ejecuto la compilacion instrumentada.
- El anillo de foco de teclado de Capsulas no existe como tal; se mide el del cajon.
- El asa de edicion tapa la primera letra del titulo de las baldosas deslizadoras; es geometria
  previa, no de esta tarea, y no se cambio.
