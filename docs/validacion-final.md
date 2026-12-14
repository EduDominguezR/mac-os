# Validación final de MacDock

**SUPERADA:** ejecutada y comprobada. **FALLIDA:** ejecutada con un error o sin satisfacer el criterio. **PENDIENTE:** no se pudo comprobar en las condiciones requeridas.

## Compilación

Versión del producto: `3.7.0.0`. «Cierre 1.0» es el nombre de esta fase, no una rebaja de la versión instalada. **SUPERADA en seco:** PE32+ x64, manifiesto `asInvoker`, versiones gestionada y de archivo coherentes, cuatro recursos Inter/OFL y cuatro entradas en el ZIP sin scripts. El instalador y el desinstalador son copias byte a byte del ejecutable compilado. No se ejecutó ninguno.

Compilado el 2026-12-07 a las 22:08 (hora local), con `build.ps1` y su compilador x64, C# 5 y avisos como errores. Árbol de `src`: `61258119167ca3c828601348c236a93207daa735`; blob de `build.ps1`: `ca26227279ea84927b175afadea67980c4c371e1`. Defender completó los escaneos del ejecutable y el ZIP sin detecciones. SmartScreen no se probó porque no se abrió el paquete. Los binarios anteriores eran del mismo día a las 20:37, antes del lanzador, y se conservaron en `%TEMP%\opencode\macdock-1.0\referencia-0e2255d`.

| Artefacto | Bytes | SHA-256 |
|---|---:|---|
| `%TEMP%\opencode\macdock-1.0\V1\build\MacDock.exe`, `dist\Instalar MacDock.exe` y `dist\Desinstalar MacDock.exe` | 953344 cada uno | `132685B6FB7E85A4D21622CFB9C0E74420C8DE6B983DA9CA55FD8A10D20580A1` |
| `Releases\MacDock-Instalador.zip` | 834801 | `6C1D017EC3203BBE0F975DAC97E6D2AFC99AC7BB8DD772530246F07D147C7B2B` |
| `dist\LEEME.txt` | 4722 | `3E01C7DED480828DC922EC5378FB7AA80A85EFFE259B4196048196DC2D01342C` |
| `dist\Inter-licencia-OFL.txt` | 4377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |

**PENDIENTE, reposo comparable con S2:** el primer plano cambió en ambas series de 3 × 60 s con `tools/medir.ps1`. Las medianas observadas fueron 38,32 MiB Private, 0,530 % CPU, 679 handles y GDI/USER 86/45; en la segunda, 34,61 MiB, 0,104 %, 553 y 74/43. No se aceptan como mediciones de reposo ni permiten atribuir el pico al lanzador cerrado. No se revirtió ningún bloque con estas tomas.

## Instalación

| Caso | Estado | Evidencia |
|---|---|---|
| Restauración y limpieza en seco | SUPERADA | `tools/DryRun.cs` verificó respaldos JSON, TSV, CLIXML y `.reg`, preservación de `config.ini`, retirada de accesos simulados y conservación de respaldos si falla una restauración. |
| Registro real, inicio automático, copia y actualización/desinstalación | PENDIENTE | No se ejecutaron los binarios de instalación. Véase [el procedimiento para VM](prueba-manual-instalacion.md). |
| Regresión de todos los módulos en primer plano | PENDIENTE | El banco del lanzador no sustituye 60 ciclos con Finder, Spotlight, isla, Centro de Control y el Dock completo. La prueba de Ajustes fuera de pantalla no cuenta como reposo. |

## Lanzador

Catálogo de accesos `.lnk` de Inicio, anclados ordenables, cuadrícula/lista, recientes propios y búsqueda con el puntuador de Spotlight. La búsqueda también puede mostrar documentos recientes locales. No sustituye Inicio: se abre desde el menú del Dock, con el atajo configurable o con el icono opcional (apagado por defecto).

- **SUPERADA en banco:** 60 aperturas y cierres con búsqueda después de cinco de calentamiento, sobre accesos propios. En la primera serie: 31,57 → 32,23 MiB Private; 502 handles desde el ciclo 10; GDI/USER 67/21; 16 hilos. Mediana de 10 aperturas del catálogo: 86,51 ms. Segunda serie, tras V3: 32,16 → 32,79 MiB, 595 handles desde el ciclo 10 y GDI/USER 67/22. No se tipificaron los handles.
- **SUPERADA en seco:** menú contextual, verbo `runas`, cancelación UAC 1223 y política de confirmación de energía. **PENDIENTE:** elevación, energía, lanzamiento real de Notepad, foco físico con SendInput y CPU/asignaciones por cuadro.
- **No implementado:** catálogo de apps empaquetadas, categorías, imagen de cuenta y animación propia del hover y del menú contextual. El perfil muestra iniciales.

### L2: validación parcial (sin actualizar el paquete)

| Caso | Estado | Evidencia |
|---|---|---|
| Catálogo filtrado | SUPERADA | 85 aplicaciones, 3 duplicados y 23 entradas ocultas en este equipo. Mismo nombre y destino sin distinguir mayúsculas: se prefiere Inicio del usuario. Se conservan `.lnk` con destino `.exe`, `.msc`, `.cpl`, `.appref-ms` o sin destino devuelto por un acceso legible; también `.appref-ms` directos. Se ocultan documentos, URL, destinos no admitidos y enlaces ilegibles. |
| Búsqueda y teclado | SUPERADA en banco | Lista plana, primer resultado seleccionado, coincidencias por acentos, URL `ms-settings:bluetooth` estática, ruta conocida de Descargas y Escape que limpia la consulta antes de cerrar. Las acciones nuevas no se anclan ni ofrecen elevación. No se ejecutaron los resultados. |
| Panel y cabecera | SUPERADA en banco | Sin marco ni botón en la barra de tareas, radio escalado y límite geométrico del 90 % comprobado en 100/125/150 % simulados. La búsqueda se distingue como acción principal; conserva un `TextBox` sin borde para edición e IME. El contraste del texto especificado para píldora y atajo es al menos 7,81:1; no mide el texto de ayuda renderizado por Windows. |
| Contenido propio, pie, cristal y animaciones nuevas | PENDIENTE | Se conservan la lista, botones, menús y fundido de L1. No hay chips de carpetas, secciones de Favoritos y Recientes en un scroll único, pie nuevo ni captura de cristal. |
| Entradas del sistema | PENDIENTE | Sin prueba ni registro de Ctrl+Esc, sin botón nuevo en la barra y sin hook Win. No se interceptó el botón Inicio de la barra de tareas. Se conservan menú, icono opcional y atajo configurable de L1. |

Banco del panel L2: 60 ciclos después de cinco de calentamiento, 32,75 → 33,51 MiB Private (+0,76), 582 → 585 handles, GDI/USER 68/22 → 67/22 (pico GDI 80) y 17 hilos en todas las muestras. Mediana de 10 aperturas del catálogo de prueba: 118,26 ms, sin separar frío y caliente. El banco no midió tipos de handles, CPU de animación, asignaciones por cuadro ni timers. No se verificaron capturas, Notepad, IME, energía, administrador, juegos, escritorio seguro ni pantallas físicas adicionales.

Compilación L2: **SUPERADA**, desde `cdc166f`, C# 5/x64, en `%TEMP%\opencode\macdock-1.0\L2-final\build\MacDock.exe`. SHA-256 `44AA5562525B164733250E496F9F541D472610C2AE1AAFE0F3D7EF8C3FB10ABC`. Defender terminó el escaneo el 2026-12-07 a las 22:25:26 (hora local), sin detecciones. No se ejecutó ningún instalador ni se publicó el ZIP generado por el build de prueba.

Reposo L2: **PENDIENTE**. Con el lanzador cerrado y sin hook, `tools/medir.ps1` dio medianas de 36,00 MiB Private, 0,244 % CPU, 589 handles y GDI/USER 74/44 (3 × 60 s). El primer plano cambió entre el inicio y el final; la serie no es comparable con S2 y no justifica revertir ningún bloque. Sin medición con hook activo: no está implementado.

### L2b: contenido propio

| Caso | Estado | Evidencia |
|---|---|---|
| Superficie, lista y navegación | SUPERADA en banco | `LauncherSurface` dibuja el contenido con doble búfer. Se conserva el `TextBox` sin borde. El banco comprobó búsqueda, foco en resultados, Escape, navegación de menús y liberación del timer de desplazamiento. Los iconos se piden al Shell en el worker, con 64 slots por ventana. |
| Secciones y chips | SUPERADA en banco | Favoritos, recientes propios y catálogo. El chip Utilidades (tres accesos de prueba) filtra solo el catálogo. Se comprobó el arrastre por eventos de ratón inyectados en la propia vista, la persistencia del orden y el cambio lista/cuadrícula. La geometría del panel se simuló a 100/125/150 %. |
| Pie y menús | SUPERADA en banco | Se comprobaron las acciones visibles del pie y el menú contextual. Bloquear y la confirmación y cancelación de Reiniciar se probaron solo con delegado. No se lanzaron carpetas, Configuración ni aplicaciones. |
| Objetivo de Private ≤ +2 MiB | FALLIDA en la serie reportada | +2,59 MiB. No supera el umbral de rechazo de +3 MiB repetible; no hubo reversión. |
| Reposo con el lanzador cerrado | SUPERADA por mediana | `L2b-final`, 3 × 60 s con `tools/medir.ps1`: 35,20 MiB Private, 0,039 % CPU, 591 handles y GDI/USER 70/41. Mismo primer plano al inicio y al final. Hubo un pico de CPU del 0,387 % en una muestra; no se repitió en las otras dos. [Procedimiento manual](reposo-lanzador.md). |

Serie **L2b-pie-final**, 60 aperturas/búsquedas/cierres tras cinco de calentamiento, muestras cada diez: 31,59 → 34,18 MiB Private, 572 → 577 handles (577 desde el ciclo 10), GDI/USER 69/21 → 74/22 (GDI 64–75 después del ciclo 0), 17 hilos durante toda la serie. Entre los tipos, Event 111→113, Section 27→28, e IoCompletion 10→11; Thread 14, Key 101, Mutant 40 y File 37 no cambiaron. Desde el ciclo 10 no cambió ningún tipo. No quedó timer de desplazamiento tras el cierre. Apertura caliente del catálogo de prueba: mediana de 10, 55,38 ms.

Tres capturas al 50 % con DPI 125 % simulado en `%TEMP%\opencode\macdock-1.0\L2b-pie-final`: `oscuro.png`, `claro.png`, `busqueda.png`. Los pares medidos para acento, foco y texto secundario dieron al menos 4,91:1; no se midió el texto de ayuda nativo. **PENDIENTE:** Notepad real, IME y lector de pantalla reales, tiempo de apertura en frío, CPU durante la interacción y asignaciones por fotograma. No se regeneraron `dist` ni `Releases` del repositorio.

Compilación normal **SUPERADA** desde `1bb39ef`: C# 5/x64, `%TEMP%\opencode\macdock-1.0\L2b-final\build\MacDock.exe`, 975360 bytes, SHA-256 `BC7A8FD36D9076CA259043922155BEBBFD1143C9DAEF8786B444DA2BF262DCC1`. Defender completó el escaneo a las 22:44:56 (hora local), sin detecciones.

### L2c: transiciones, entradas y paquete

| Caso | Estado | Evidencia |
|---|---|---|
| Cristal | FALLIDA, retirado antes del commit | Sonda de 120 repintados por variante a 60 Hz: +0,89 MiB Private, 10,90 % de un núcleo con el material simple y 99,62 % con el prototipo. Se conserva el material simple sin captura. |
| Transiciones | SUPERADA en banco | Fundido del panel y escala interior con el resorte de la isla; fundido al cambiar contenido y revelado de menús. El banco verificó que no queden timers de fundido ni desplazamiento al cerrar. La escala no modifica el tamaño de la ventana ni el del cuadro de texto. CPU de interacción normal y asignaciones por cuadro no verificadas. |
| Entradas sin hook | PENDIENTE de clic físico | Se conservan Dock opcional y atajo configurable. Botón propio de la barra superior apagado por defecto; geometría verificada en banco. Ctrl+Esc **FALLIDA**: `RegisterHotKey` devolvió error 1409, sin registro en producción. |
| Tecla Windows | PENDIENTE, no implementada | No hay hook, máscara, medición de supresión ni latencias del callback. No se intercepta el botón Inicio de la barra de tareas. |
| Reposo | SUPERADA en perfil aislado | `L2c-reposo`, 3 × 60 s: 32,04 MiB Private, 0,033 % CPU, 530 handles y GDI/USER 57/28. El primer plano coincidió al inicio y al final. Lanzador cerrado, sin hook, sin ocultar la barra de tareas ni iniciar la barra superior; no es una comparación directa con S2. Sin toma con hook activo. [Procedimiento manual](reposo-lanzador.md). |

Serie funcional `L2c-entradas`, 60 ciclos tras cinco de calentamiento: Private 31,70 → 34,00 MiB (+2,30), 572 → 577 handles (todos los tipos estables desde ciclo 10), GDI/USER 69/21 → 74/22, 17 hilos y apertura caliente 59,03 ms (mediana de 10). No supera el umbral de rechazo, aunque no alcanza el objetivo de +2 MiB del lanzador.

**Paquete SUPERADO en seco:** código `bf281ce`, C# 5, PE32+ x64, `asInvoker`, versión `3.7.0.0`, cuatro recursos Inter/OFL y cuatro archivos sin scripts en el ZIP. Los hashes coinciden tras publicar. Defender no detectó amenazas en el build (22:56:34) ni en el ZIP (22:56:36). No se abrieron los ejecutables del paquete. Respaldo anterior: `%TEMP%\opencode\macdock-1.0\referencia-antes-L2c-20261207-225639`.

| Archivo | Bytes | Fecha local | SHA-256 |
|---|---:|---|---|
| `%TEMP%\opencode\macdock-1.0\L2c-final\build\MacDock.exe` y ambos `.exe` de `dist` | 977408 cada uno | 2026-12-07 22:56:31 | `8D05ACBBC80628E34E48CE676D2DEDCAAEF9430AC533B84020921E5EE87DF220` |
| `Releases\MacDock-Instalador.zip` | 855737 | 2026-12-07 22:56:33 | `DADA8DA1BB27C03D5B7013AA72840095D41407A06F42E875FE5D69AD53B3665E` |
| `dist\LEEME.txt` | 4722 | 2026-12-06 19:57:52 | `3E01C7DED480828DC922EC5378FB7AA80A85EFFE259B4196048196DC2D01342C` |
| `dist\Inter-licencia-OFL.txt` | 4377 | 2026-11-24 10:59:56 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |

### L3: avance del bloque A

| Parte | Estado | Evidencia |
|---|---|---|
| A1, apps empaquetadas (`c6b735e`) | SUPERADA en banco; objetivo de memoria FALLIDO | Shell AppsFolder en STA, 24 apps empaquetadas con el corpus de prueba y Calculadora presente. La ruta de activación se comprobó con delegado. `L3-A1`: 36,14 MiB al cerrar ciclo 60, +2,14 frente a L2c (34,00 MiB), por encima del objetivo +1 MiB y por debajo del umbral de rechazo. Handles por tipo estables desde ciclo 10; apertura fría 555,70 ms y caliente mediana 58,34 ms. |
| A2, búsqueda unificada (`cfef2aa`, revertido en `ba1e810`) | FALLIDA | Se verificaron cálculo, orden con fila web sin ejecutarla y confirmación delegada. Private al ciclo 60: 39,84 MiB y 39,57 MiB, +3,70 y +3,43 frente a A1. Se revirtió solo A2. En la repetición, primer resultado 203,51 ms y mediana posterior 210,39 ms; no son mediciones del código conservado. |
| A3, entradas sin hooks (`f45c7f0`) | SUPERADA en banco | Se conservaron valores explícitos, se comprobó el default con clave ausente y la geometría de esquina con coordenadas negativas. Nuevo atajo y activación por esquina en el Dock integrado: PENDIENTE de prueba física. No se añadió ningún hook. |
| A4, higiene | PENDIENTE | No se cambiaron los defaults de hooks ni se fusionaron los bancos. |
| Punto de control y L4 | PENDIENTE | No se inició L4; faltan A4 y el reposo del bloque A completo. No se regeneró el paquete del repositorio. |

Serie `L3-A3`, 60 ciclos tras cinco de calentamiento: Private 33,77 → 35,66 MiB; handles 663 → 669, sin crecimiento lineal (669 desde ciclo 30); GDI/USER 69/22 → 82/23; 17 hilos. Apertura caliente mediana 61,12 ms; fría 430,06 ms. No se probaron lanzamientos reales de Bloc de notas ni Calculadora, IME, lector de pantalla, Windows 10, DPI físico ni multimonitor físico.

Build temporal normal desde `f45c7f0`: `%TEMP%\opencode\macdock-1.0\L3-parcial\build\MacDock.exe`, 981504 bytes, SHA-256 `AC84E9107D3B7C45AC37201E62817C3D7FE6C14565131B1B5C17FC8F316378E5`. Defender terminó el escaneo el 2026-12-07 a las 23:33:01 (hora local), sin detecciones. No se ejecutó ni se instaló ese build.

### Continuación L3 y entrega L4

| Parte | Estado | Evidencia |
|---|---|---|
| C1a, búsqueda estática `32d3385` | SUPERADA | 36,10 MiB al cierre, +0,44 frente a A3, 668 handles estables desde ciclo 10. Primera consulta 201,12 ms; posteriores 209,98 ms de mediana. Cálculo, Configuración, web codificada sin abrir y energía con delegado. No se hace red al escribir. |
| C1b, índice `824c122` → `3327675` | FALLIDA, revertida | 36,13 MiB sin índice frente a 39,85 con índice no agrupado (+3,72); repetición 39,83 (+3,70). Heap de diagnóstico 2,24 frente a 4,35 MiB y 17 frente a 21 hilos; el proveedor añadió recursos nativos y trabajo administrado. Sin `GC.Collect`. Permanecen archivos recientes. |
| C2, catálogo `8681268` | SUPERADA | Primer contenido 57,30 ms, catálogo completo 417,26 ms, reapertura mediana 58,56 ms. Private 36,28 MiB al ciclo 60 frente a 36,10 de C1a (dentro del ruido; no se promete ahorro). GDI por muestra: 69/64/74/84/70/80/67, USER 22/23/23/23/23/23/23; no hay tendencia lineal. |
| C3, higiene `8c94d8e` | SUPERADA | Configuraciones con clave ausente no instalan los dos hooks opcionales; la prueba preservó valores explícitos. Se compiló el banco unificado fuera del paquete. |
| B1, layout `c640948` | SUPERADA en banco | Pie contenido en la superficie de prueba, chips cortos y normalizados, índice lateral y anclado inicial de apps conocidas. Private 37,39 MiB y mediana caliente 60,21 ms. |
| B2, pulido `1f230ed` | SUPERADA en banco | Borde y reflejo superior, ficha y atajo más discretos, hover con el resorte de la isla. Private 36,89 MiB al ciclo 60, handles 691 → 696 estables desde ciclo 10, GDI/USER 69/27 → 68/28, y reapertura mediana 60,37 ms. |
| B3, cristal `b28fb7f` → `0a7933f` | FALLIDA, revertida | 120 repintados: **21,07 % simple, 80,37 % compuesto (3,81×), +2,25 MiB Private**. Límites: 1,5× y +1 MiB. La captura de escritorio no se aplicó en el banco; la sonda usó fondo sintético. Mosaico sintético en `capturas/mosaico-l4.png`, no incluido en el paquete. |
| Paquete final | SUPERADA en seco | Desde `0a7933f`, PE32+ x64, `asInvoker`, versión `3.7.0.0`, solo cuatro entradas. Defender sin detecciones en el build, el ZIP y cada uno de los cuatro archivos. Ningún instalador ejecutado. |
| Reposo final, `L4-reposo` | SUPERADA en perfil aislado | Mediana de 3 × 60 s: 30,66 MiB Private, 0,042 % CPU, 529 handles y GDI/USER 57/26. Mismo primer plano al inicio y al final. Lanzador cerrado, barra superior y hooks opcionales desactivados. |
| Prueba integral del Dock | PENDIENTE | No se certifican 60 ciclos con todos los módulos ni activaciones reales de Bloc de notas o Calculadora. IME, lector de pantalla, Windows 10, DPI y multimonitor físicos no verificados. |

**Punto de control L3** (antes de L4): 35,97 MiB Private al ciclo 60 frente a 34,00 MiB en L2c; 668 handles estables por tipo desde el ciclo 10. Primera vista fría 70,34 ms, catálogo frío completo 414,52 ms frente a 430,06 ms antes, reapertura mediana 58,67 ms frente a 59,03 ms en L2c. Reposo aislado 3 × 60 s: 32,64 MiB, 0,039 %, 529 handles, GDI/USER 57/26 y mismo primer plano al inicio y al final. Solo se revirtió el índice.

| Archivo de la entrega | Bytes | Fecha local | SHA-256 |
|---|---:|---|---|
| Build `%TEMP%\opencode\macdock-1.0\L4-final\build\MacDock.exe`, `dist\Instalar MacDock.exe` y `dist\Desinstalar MacDock.exe` | 990208 cada uno | 2026-12-08 09:47:16 | `D7BEC4757AED983D7EF0A2056F93EAA329AC2F84CE8A41A408DFD3F41CFE976A` |
| `dist\LEEME.txt` | 4722 | 2026-12-06 19:57:52 | `3E01C7DED480828DC922EC5378FB7AA80A85EFFE259B4196048196DC2D01342C` |
| `dist\Inter-licencia-OFL.txt` | 4377 | 2026-11-24 10:59:56 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |
| `Releases\MacDock-Instalador.zip` | 865989 | 2026-12-08 09:47:17 | `B6D438CE8257D2406116DCBB2EF9AAA9AF68E211B3EB402D66320BFEA161F193` |

## L5: Liquid Glass optativo

Se cachea solo un bitmap opaco de 24 bits del tamaño de la superficie, compuesto al abrir a partir de una captura. Al pintar se copia el rectángulo sucio a escala 1:1 con `SourceCopy`. El ajuste queda apagado por defecto; no se actualizó el paquete L4.

| Diagnóstico (`L5-diag`, 120 operaciones por caso) | Panel / ficha, ms medios |
|---|---:|
| Formato ARGB / PArgb / RGB opaco | 1,731/0,214 · 1,192/0,023 · 1,688/0,169 |
| RGB 1:1 / escalado 2× / BitBlt | 1,688/0,169 · 2,049/0,185 · 1,487/0,659 |
| SourceOver / SourceCopy opaco | 1,688/0,169 · 1,031/0,130 |
| Calidad de composición por defecto / alta | 1,688/0,169 · 12,109/0,621 |
| Escala 2×, vecino más próximo / bicúbico | 2,049/0,185 · 21,324/2,065 |
| Recorte rectangular / redondeado reconstruido por cuadro | 1,688/0,169 · 3,262/0,322 |

| Criterio | Estado | Evidencia |
|---|---|---|
| a. Panel ≤ 8 ms, ficha ≤ 2 ms | SUPERADA en el escritorio disponible | `L5-verificacion` con vidrio, media/p95 panel 5,394/6,621 ms y ficha 0,814/0,932 ms. En `L5-simple`, 4,293/5,401 y 0,663/0,970 ms. Se repintó el lanzador, no solo el bitmap. |
| b. Interacción | SUPERADA en banco; manejo físico PENDIENTE | Recorrido de 3 s con eventos de ratón y rueda en la superficie propia: 24,36 % de un núcleo, p95 6,517 ms. |
| c. Memoria y recursos | SUPERADA | Private abierto 31,81 → 33,84 MiB sin/con vidrio; al ciclo 60, 36,95 → 37,44 MiB (+0,49). Con vidrio, 695 handles estables desde el ciclo 10; GDI/USER 69/27 → 77/28 con oscilaciones, no crecimiento lineal. El banco comprobó la liberación del fondo al cerrar. |
| d. Reposo | SUPERADA en perfil aislado | Mediana de 3 × 60 s con el lanzador cerrado y el cristal habilitado: 30,72 MiB Private, 0,026 % CPU, 496 handles, GDI/USER 57/26. Mismo primer plano al inicio y al final. Private +0,06 MiB frente al reposo aislado de L4, dentro del ruido. |
| e. Contraste y mosaico | PENDIENTE | No se pudo verificar que el fondo capturado coincidiera con la ventana de prueba. No se publicó un mosaico con un fondo de procedencia no confirmada. |

Build normal de prueba `%TEMP%\opencode\macdock-1.0\L5-reposo\build\MacDock.exe`, SHA-256 `CE397CD8CD16FBB5E982F869B0C6C3AF12C6FD86862E045DAB83EE5603274806`. Defender no detectó amenazas. No se instaló nada.

## C4: Desplegables de dispositivos en Cápsulas

| Comprobación | Estado | Evidencia |
|---|---|---|
| Parte 1: cobertura y alineación | SUPERADA en banco; pantalla real PENDIENTE | Ocho redes, anclaje inferior, área de trabajo simulada de 1536×824. A 100/125/150 %, el panel subió 308/181/151 px (al 150 % se ocultó Música para dejar espacio). L5 no tenía captura en esas franjas: error absoluto medio/máximo por canal 25,423/128 · 14,948/128 · 12,358/128. C4 conserva el desplazamiento de ventana y deja los tres errores en 0/0 en los márgenes, contra la referencia en coordenadas de pantalla. |
| Parte 1: Private | SUPERADA en banco | C4 frente a L5, abierto: +0,41/+0,28/+0,28 MiB a 100/125/150 %. Tras 60 cierres: 29,32 frente a 29,34 MiB (−0,02). |
| Parte 2: aspecto y acciones | SUPERADA en banco; pantalla real PENDIENTE | Wi-Fi, Bluetooth y audio comparten el cristal, reflejo y borde de Cápsulas; filas con relieve al pulsar, tinte y marca de conexión, texto de trabajo/error y barra fina. El velo aumenta bajo el texto para que se lea sobre fondos opuestos al tema. Límite analítico conservador de contraste secundario en filas: 7,1:1 claro y 4,7:1 oscuro, no medición de pantalla. Banco con 0/1/5/12 filas y nombres largos, 2 temas, 3 fondos y 3 escalas; los clics y la rueda mantuvieron índice, orden y acción, y una acción en curso bloqueó el clic en ambos modos. Dos PNG de Wi-Fi clásico (claro y oscuro) idénticos byte a byte antes/después. Preferencias de Windows y dispositivos reales no se abrieron. |
| Parte 2: 60 ciclos por módulo | SUPERADA en banco (sin primer plano) | Diferencia C4−L5 en Wi-Fi/Bluetooth/Audio: +0,70/+0,24/+0,13 MiB abiertos; +0,15/−0,31/−0,39 MiB al ciclo 60. C4 se estabilizó en 269 handles y GDI/USER 12/8 tras cerrar, sin fondo, lectura, animación ni control vivos. Conserva la animación existente y el caso sin animación al expandir hacia arriba con captura. |
| Reposo | SUPERADA en perfil aislado | Mediana de 3 × 60 s con el Centro cerrado: 30,34 MiB Private (−0,38 frente a L5), 0,049 % CPU (rango 0,029–0,199 %), 511 handles y GDI/USER 68/35. Mismo primer plano al inicio y al final. Build medido `F4E3A9B69CF44FE9D73C592B2C661647AED40CB04C1C5E26E2B4AD7870DCD983`, anterior al ajuste de opacidad del desplegable oscuro. |
| Capturas y entrega | PENDIENTE | Dos intentos: el fondo de prueba se reconoció en la captura, pero no se pudo validar el fotograma con el panel abierto. `capturas/mosaico-c4.png` no se publicó; no se actualizaron `dist` ni el ZIP. Dispositivos reales, Windows 10, 150 % físico y multimonitor: NO VERIFICADO. |

Build final temporal `%TEMP%\opencode\macdock-1.0\C4-entrega\build\MacDock.exe`, SHA-256 `23CB8EC9327AAD6F8EFDEE15EA45284CECE0293DB16F2BBF4065E68CECCDB5BD`. Defender no marcó los binarios escaneados. No se instaló nada.

## T1: Barra de tareas de Windows y paquete L5 + C4 + T1

| Comprobación | Estado | Evidencia |
|---|---|---|
| Diagnóstico | SUPERADA en banco | `Diagnostico=0` no produjo trazas de aparición. Con `1`, una línea por episodio completado con hora, primer plano, `trayWnd`, `trayShowHook`, evento previo, origen, distancia al borde y tiempo hasta ocultarse. La espera vencida se registra aparte. |
| Eventos y bandeja | SUPERADA en banco | `SHOW/HIDE` de ambas barras simuladas; mensaje registrado `TaskbarCreated`; cambio de pantalla y transición de pantalla completa. Ocultación antes del sondeo; espera Win+B limitada a 2 s como respaldo, cierre al perder foco y protección del desbordamiento simulado. Sin hooks ni temporizadores nuevos. No se identificó el desencadenante de la captura original. |
| 60 ciclos | SUPERADA en banco | Private 23,21 → 25,22 MiB; 284 → 285 handles (estable desde el ciclo 10), GDI/USER 31/21 constantes, sin timers de bandeja vivos. |
| Barra real y reposo | SUPERADA | `ABM_GETSTATE=1` antes, durante y después. `Shell_TrayWnd` visible → oculta con `HideTaskbar=1` → visible al cerrar; sin barra secundaria ni marcador residual. La primera prueba abortó con un marcador **simulado** `A\|1`, retirado tras comprobar que el shell real seguía intacto. Medianas de 3 × 60 s: 31,25 MiB Private, 0,033 % CPU, 529 handles y GDI/USER 57/26. Mismo primer plano al inicio y al final. Private +0,91 MiB frente al reposo aislado de C4, dentro del ruido; C4 se midió sin ocultar la barra. |
| Configuración L5 y paquete | SUPERADA en banco y verificación estática | Sin clave, el vidrio del lanzador está apagado; valores guardados 1/27/42 se conservaron tras guardar y recargar. PE32+ x64, `asInvoker`, cuatro archivos idénticos entre ZIP y `dist`. Defender no detectó amenazas en el ZIP ni en ninguno de los cuatro archivos. Se actualizaron `dist` y `Releases` y se verificó que los hashes coinciden con los archivos escaneados. No se ejecutaron los distribuibles. |

| Archivo | Bytes | Fecha local | SHA-256 |
|---|---:|---|---|
| `MacDock-Instalador.zip` | 872445 | 2026-12-08 12:01:35 | `665EB0643B2980D68A9FC7B4F8442D6647EE333E2A50BC2ED4FF20964FE9F838` |
| `Instalar MacDock.exe` | 998912 | 2026-12-08 12:01:33 | `F2744FEF9DB1EEF9B3FA9BF2577A0E6540E3BE2BBCB18D3850D27AD50D264406` |
| `Desinstalar MacDock.exe` | 998912 | 2026-12-08 12:01:33 | `F2744FEF9DB1EEF9B3FA9BF2577A0E6540E3BE2BBCB18D3850D27AD50D264406` |
| `LEEME.txt` | 4722 | 2026-12-06 19:57:52 | `3E01C7DED480828DC922EC5378FB7AA80A85EFFE259B4196048196DC2D01342C` |
| `Inter-licencia-OFL.txt` | 4377 | 2026-11-24 10:59:56 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |

NO VERIFICADO: Win+B y paneles nativos en uso interactivo, reinicio real del Explorador, suspensión/reanudación, monitores adicionales físicos, Windows 10 e instalación. La inclusión de C4 no cambia el estado de su mosaico.

## W1: Tecla Windows opcional y reposo de la isla

| Comprobación | Estado | Evidencia |
|---|---|---|
| Configuración y máquina de estados | SUPERADA en banco puro | Perfil nuevo y perfil anterior sin clave: `LanzadorTeclaWin=0`; guardar `1` y volver a cargarlo conserva el valor. Win suelta abre/cierra según el estado del lanzador; el banco verifica el resultado `Tap`, no la apertura real. Win+E/Win+L se cancelan; Win mantenida no actúa; dos toques dan dos `Tap`; la repetición de tecla no añade toques. También se verificaron ambas teclas Win, exclusión y desborde del reloj de entrada. |
| Hook compartido | SUPERADA | En ejecución: 0 con ambas opciones apagadas; 1 con W1; Quick Look conservó el mismo hook, y al apagar ambos volvió a 0. No se inyectó la tecla Windows. Si Windows retira silenciosamente el hook, Inicio vuelve a recibir la tecla; la retirada no tiene notificación que registrar. El fallo de instalación sí se registra con diagnóstico. |
| Latencia del manejador | FALLIDA en frío; SUPERADA en caliente en banco sintético | 4.800 llamadas directas, sin `SendInput` ni `PostMessage`: p95 0,0010 ms, máximo en caliente 0,0120 ms y en calentamiento 2,2046 ms (máximo inicial de la otra ejecución: 2,3141 ms). No demuestra un máximo inferior a 1 ms en frío. |
| 60 ciclos | SUPERADA en banco; primer plano PENDIENTE | Apertura/cierre por mensaje interno, sin teclado: Private 30,23 → 31,75 MiB; handles 462 → 464 (estables desde el ciclo 20); GDI/USER 35/28 → 35/28. Las ventanas cerraron y se liberaron, pero no obtuvieron el primer plano. |
| Reposo con la isla y ablaciones | FALLIDA en el candidato inicial; nueva medición PENDIENTE | Con todo activo, 0,205 % de CPU. Quitar la isla redujo CPU y cambios de contexto; quitar solo sus widgets no mejoró la mediana. Ambas tandas sin multimedia fueron inválidas por el primer plano. Después dejó de estar disponible `Shell_TrayWnd`; no se reinició el Explorador. La barra volvió a visible manualmente tras las dos tandas que la encontraron oculta y no quedó marcador. |
| Corrección multimedia | SUPERADA en banco puro; efecto en reposo PENDIENTE | El sondeo de 5 s con música en pausa se conserva. Ya no se notifica una lectura en pausa si posición, título, artista y carátula no cambian; se evita llegar a `Island.ApplyMedia` y `ShowFrame` por duplicado. Primera lectura, salto en pausa y reanudación probados. No se atribuye al cambio una reducción de CPU sin medirla. |
| Entrega | PENDIENTE | Candidato original: `B2A818441E3872FD00A9AF139A9F5EF26A0462C1BF74F0B26EE53AE17385B2F8`. Candidato con la corrección: 1 001 984 B, 2026-12-08 12:49:41, SHA-256 `0E11D90A5E0A3C00A4DC54A5C2DFF81DF52E6B4C657488E791D841B6C1C3D3E7`. Defender no detectó amenazas en los builds escaneados. El ZIP y `dist` siguen en T1. |

Medianas de 3 × 60 s del candidato original. Cambios de contexto calculados a partir de los hilos que seguían vivos al final de cada intervalo; no cuentan hilos efímeros.

| Perfil | CPU % | Private MiB | Handles | Contexto/s | Validez |
|---|---:|---:|---:|---:|---|
| Todo activo | 0,205 | 39,76 | 755 | 53,04 | Primer plano constante |
| Sin isla | 0,033 | 31,18 | 527 | 16,12 | Primer plano constante |
| Sin widgets Hoy/Sistema | 0,238 | 44,03 | 748 | 53,46 | Primer plano constante |
| Sin música ni letras | 0,052 / 0,037 | 31,16 / 30,95 | 527 / 527 | 14,94 / 13,71 | No válido en ambos intentos |
| Sin esquinas | 0,597 | 46,84 | 774 | 366,29 | No válido: cambió el primer plano |
| Sin animaciones de ventanas | — | — | — | — | No medido |

NO VERIFICADO: tecla física, IME, Windows 10, otros remapeadores, reacción de Defender al instalar W1 y efecto de la corrección en CPU/Private/handles de reposo.

## W2: Coste multimedia de la isla y cierre de W1

La barra principal estaba visible (`ABM_GETSTATE=1`, sin secundaria). Edge y Spotify estaban en ejecución; GSMTC identificó solo Spotify en pausa. No se cerró ni se inició ningún reproductor del usuario. La condición sin sesión multimedia es **NO VERIFICADA**. El banco usó un Form propio y comprobó su HWND y el estado de GSMTC en cada tanda.

| Perfil con Spotify en pausa | CPU % | Private MiB | Handles | Contexto/s | Hilos |
|---|---:|---:|---:|---:|---:|
| A. Todo activo | 0,049 | 39,09 | 615 | 26,68 | 18 |
| B. Sin isla | 0,040 | 31,20 | 526 | 14,52 | 10 |
| C. Isla sin música ni letras | 0,034 | 31,41 | 528 | 15,85 | 10 |
| D. Sin widgets Hoy/Sistema | 0,059 | 38,61 | 610 | 24,91 | 18 |
| E. Sin esquinas | — | — | — | — | — |
| F. Sin animaciones de ventanas | — | — | — | — | — |

Las cifras son medianas de 3 × 60 s. Contexto/s no cuenta hilos que nacieron y terminaron entre muestras. A frente a C: **+7,68 MiB, +87 handles, +8 hilos, +10,83 cambios de contexto/s y +0,015 puntos porcentuales de CPU**. C frente a B: +0,21 MiB. La meta de CPU se cumplió; con multimedia activa, A quedó +7,89 MiB sobre B, fuera de la meta de +3 MiB.

Solo con la multimedia activa, frente a B y C, se observaron los ensamblados `System.Runtime`, `System.Runtime.InteropServices.WindowsRuntime`, `System.Runtime.WindowsRuntime`, `Windows.Foundation`, `Windows.Media` y `Windows.Storage`, y las DLL `OneCoreUAPCommonProxyStub.dll`, `Windows.ApplicationModel.dll`, `Windows.Media.MediaControl.dll` y `wintypes.dll`. `policymanager.dll` fue adicional frente a B, pero no frente a C. El inicio de MacDock no lanzó PowerShell para multimedia: PowerShell era el orquestador de la prueba. El contraste aísla la ruta multimedia (GSMTC y sondeo), no asigna cada MiB a una DLL.

- **Coste multimedia confirmado.** Para informar de una sesión en pausa, MacDock necesita consultar GSMTC aunque el usuario no abra el panel. Se renombró la opción existente a «Mostrar música en la isla» y se añadió el coste medido; no cambia `IslaMedia` ni se desactivan las letras guardadas. Apagar ambas opciones evita cargar multimedia desde la isla en un proceso nuevo. Se conserva la corrección de pausa de `55b258e`. No se cambió la frecuencia del sondeo basándose en una condición sin sesión que no se pudo medir.
- **W1 SUPERADA en banco.** Se precompila el callback al instalar el hook. Tres arranques: máximos **0,2427 / 0,2681 / 0,2379 ms**, sin inyección real ni coste de `SendInput` incluido. Hook 0 con ambas opciones apagadas, 1 con W1, 1 compartido con Quick Look y 0 al desactivar ambas. En 60 ciclos por mensaje interno: handles 611 → 610 (estables desde el ciclo 10), GDI/USER 74/28 → 82/29 con oscilaciones, Private 32,84 → 34,46 MiB.
- **NO VERIFICADO:** E/F y repetición final de A/C, por pérdida del primer plano. Una tanda de esquinas se invalidó tras arrancar y antes de tomar muestras; diez intentos se descartaron sin abrir MacDock. `Shell_TrayWnd` seguía visible al terminar (`ABM_GETSTATE=1`, sin secundaria). No se reinició el Explorador. También quedan sin verificar la tecla física, IME, Windows 10, remapeadores y Defender al instalar.

**Paquete SUPERADO en verificación estática.** Binario x64 con `asInvoker`, cuatro entradas idénticas a `dist`. Defender no detectó amenazas en el ZIP ni en ninguno de sus cuatro archivos. No se ejecutaron los distribuibles. `LEEME.txt` incluye las cifras de la isla y la identidad de los ejecutables.

| Archivo | Bytes | Fecha local | SHA-256 |
|---|---:|---|---|
| `MacDock-Instalador.zip` | 875855 | 2026-12-08 16:08:09 | `EDB07F3E6A54768E366FC8569112008742FED667B5747980A84458271628BE8B` |
| `Instalar MacDock.exe` | 1003008 | 2026-12-08 16:08:05 | `5C56C9BEDC1896392484E27AC912C2E8C04347A117745FF5747054A5EB88A63A` |
| `Desinstalar MacDock.exe` | 1003008 | 2026-12-08 16:08:05 | `5C56C9BEDC1896392484E27AC912C2E8C04347A117745FF5747054A5EB88A63A` |
| `LEEME.txt` | 5565 | 2026-12-08 16:08:09 | `1AF9973C319C20106403925F00454B895BF69E083891785505F319A3A0ED8EC7` |
| `Inter-licencia-OFL.txt` | 4377 | 2026-11-24 10:59:56 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |

## D1: Superficie del ejecutable e instalador por usuario

El instalador, el desinstalador y el portable distribuyen el mismo binario con roles de arranque distintos. Lo que está presente en el PE no necesariamente se ejecuta al instalar. Las referencias de elementos retirados corresponden a `9760a9d`; las restantes, al código de D1.

| Superficie | Archivo y línea | Clasificación y decisión |
|---|---|---|
| Hooks de teclado, ratón y eventos de ventana; `SendInput` y `keybd_event` | `src/Dock.cs:764`, `:823`, `:861`, `:978`, `:1388`, `:1441`, `:4591`; `src/WinWatch.cs:40`; `src/Native.cs:241`; `src/Saver.cs:1132` | **NECESARIO** para Quick Look, tecla Windows opcional, menú de escritorio, ventanas, bandeja y multimedia. No se instala un hook desde el asistente de instalación. |
| Autoarranque y tareas programadas | `src/Setup.cs:149` en W2; `src/Setup.cs:24`, `:33`, `:81` en D1 | **SUSTITUIBLE**: enlace `.lnk` de Inicio al elegirlo; nunca se escribe `Run`. Solo se retira la entrada anterior si coincide con el destino instalado. No se encontraron tareas programadas. |
| Elevación explícita | `src/AdminRestart.cs:134`, `src/Launcher.cs:440`, `src/ShellIconRecovery.cs:194`; `src/Setup.cs:301` en W2 | **NECESARIO** para operaciones que pide el usuario en la app; **PRESCINDIBLE** en la instalación o desinstalación. Restaurar los iconos antiguos queda como acción separada en Ajustes. |
| Copia del binario, extracción y autoeliminación | `src/Setup.cs:130`, `:146`, `:219`; W2 `src/Setup.cs:195`, `:269` | **NECESARIO** copiar al destino de usuario con este ZIP de cuatro archivos, sin un EXE incrustado. La copia provisional queda dentro de la instalación. **PRESCINDIBLE**: autoeliminación; solo el desinstalador externo retira el binario reconocido. |
| Ejecución de shells y comandos | `src/Finder.cs:1289`, `src/Dock.cs:1282–1313`, `src/PowerActions.cs:76`, `src/SystemActions.cs:25`; W2 `src/FileOps.cs:108`; D1 `src/FileOps.cs:43`, `:116` | **NECESARIO** en las acciones visibles de terminal, Docker/WSL y energía. **SUSTITUIBLE**: `rundll32` por `SHOpenWithDialog`. Sin lanzamiento de PowerShell, cmd ni otro proceso desde el instalador. |
| Red y descargas | `src/IslandWeather.cs:83`, `src/Lyrics.cs:127`, `src/Launcher.cs:443–474`; `src/Dock.cs:808` | **NECESARIO** para clima, letras y búsqueda web iniciada por el usuario; vigilar Descargas no descarga ejecutables. No hay descarga en el instalador. |
| Reflexión y carga dinámica | `src/Saver.cs:1217`, `src/SysToggles.cs:248`, `src/LegacySettings.cs:482`, `src/Dock.cs:851`, `:1033`, `src/Finder.cs:1538`, `src/QuickLook.cs:238` | **NECESARIO** para WinRT, COM y preparación del hook; se usan componentes conocidos del sistema, no ensamblados descargados. |
| Base64 | `src/Saver.cs:866–871`, `src/SysToggles.cs:147`, `src/ShellIconRecovery.cs:49` | **NECESARIO** para serializar valores binarios, SSID y huella de respaldo. No es cifrado ni oculta cadenas ejecutables. |
| Enumeración de procesos y ventanas | `src/Saver.cs:49`, `:1429`, `src/Dock.cs:1272`, `:1295`, `src/AdminRestart.cs:147`; W2 `src/Setup.cs:126–139` | **NECESARIO** para multimedia, apps y acciones explícitas. **PRESCINDIBLE** en instalación: se pide cerrar MacDock sin enumerar ni forzar su cierre. |
| Ajustes automáticos, fuentes y limpieza heredada | W2 `src/Setup.cs:27–98`, `:181–205`; D1 `src/Setup.cs:63`, `:217–229` | **PRESCINDIBLE** al instalar: no se aplican preferencias del sistema, no se registran fuentes globalmente ni se borran scripts o carpetas heredados. Los enlaces ajenos y los archivos de usuario se conservan. |
| `RegisterRawInputDevices`, `VirtualAlloc`, `WriteProcessMemory`, `CreateRemoteThread`, cambios de Defender/firewall | Búsqueda estática en `src/*.cs`: sin coincidencias | **No observado.** No se modificaron protecciones ni se intentó reproducir las detecciones. |

**Metadatos:** `CompanyName`, `ProductName` y `FileDescription` son `MacDock`; `OriginalFilename` es `MacDock.exe` también en las dos copias renombradas; `FileVersion` sigue siendo `3.7.0.0`. Manifiesto explícito `asInvoker`, `uiAccess=false`, GUID de compatibilidad que comparten Windows 10/11 y DPI PerMonitorV2. Se conserva `src/dock.ico`. Compilación ordinaria de C#/.NET x64, sin ofuscador ni empaquetador de ejecutables.

El portable conserva `%LOCALAPPDATA%\MacDock`. Su opción de Inicio usa el ejecutable desde el que se abrió. El instalador no ejecuta el binario copiado, no toca copias ajenas y conserva una huella para reconocer su binario al desinstalar. En instalaciones anteriores sin huella se comprueban la entrada de desinstalación y los metadatos. Los originales de preferencias y datos históricos se conservan; Inter ya instalada se usa, con Segoe UI como alternativa.

**SUPERADA en verificación estática:** manifiesto, VERSIONINFO, recurso de icono, PE32+ x64, contenido exacto y coincidencia de SHA-256 con los archivos extraídos. El `LEEME` portable tiene ocho líneas e incluye el SHA-256 del binario. El banco en seco compila; no se ejecutó. `Start-MpScan` no detectó amenazas en los dos ZIP ni en ninguno de sus archivos. No se ejecutó ningún distribuible.

| Archivo | Bytes | Fecha local | SHA-256 |
|---|---:|---|---|
| `Releases/MacDock-Portable.zip` | 438228 | 2026-12-09 10:34:02 | `1C379BB3B8CEDCA1ECEC7D997C7D355DF1999E5B4D10BA633AA02CB8F7452C2C` |
| `Releases/MacDock-Instalador.zip` | 876076 | 2026-12-09 10:34:01 | `0AE6C57094C50015AD5347E18FAE11690161E30D3D9C4572E6ABE6D603E4B3FA` |
| `MacDock.exe`, `Instalar MacDock.exe`, `Desinstalar MacDock.exe` | 1003520 cada uno | 2026-12-09 10:34:00 | `85346BF2BC0979D51BD2946FC6367FDA8752504CFA5D7FB10A1B462038861BA0` |
| `LEEME.txt` del portable | 732 | 2026-12-09 10:34:02 | `81735EDACDB7F0F5E64C2CEB39DA152EB306693FBBB72F6470F1B975A72EC17C` |
| `LEEME.txt` del instalador | 5871 | 2026-12-09 10:30:32 | `66DDEF70E950C894C0A91F1C334B85B38FD474DABC2997986381071A730CC7EE` |
| `Inter-licencia-OFL.txt` en ambos | 4377 | 2026-11-24 10:59:56 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |

### Detecciones de Defender

- Informadas por el usuario: **Trojan:Win32/Bearfoos.A!ml**, ID `2147731250`, firma `1.465.8.0`, sobre `MacDock.exe` instalado el **08/12/2026 a las 23:49** y sobre `Instalar MacDock.exe` abierto desde el ZIP el **09/12/2026 a las 10:17**. También sobre un build de pruebas del 05/12. No se determinó qué comportamiento provocó el veredicto.
- **Behavior:Win32/MaleficAms.B**, `powershell.exe`, 06 y 07/12; ya eliminado según el usuario. Avisos anteriores: **Wacatac.H!ml** y **Bearfoos.B!ml**.
- **PENDIENTE:** envío de muestras a Microsoft y firma de código. **NO VERIFICADO:** reacción de Defender y SmartScreen con marca de descarga, y arranque portable, instalación y desinstalación reales.

## Optimización

O1 no cambió el código. Las letras se solicitan al reproducir una pista válida y su temporizador no se crea hasta que hay líneas visibles. El clima consulta en segundo plano solo con isla, clima y ciudad configurados; si el usuario lo activa debe verse desde el arranque. No hay una comparación A/B ni latencia del primer uso para una variante que no se hizo. Tampoco se midió el desglose por tipo entre arranque y tanda mixta.

## Multipantalla

**SUPERADA, simulada:** 1920×1080, secundarios a izquierda, derecha, arriba y abajo, resoluciones distintas, DPI 100/125/150 %, desaparición del secundario, coordenadas negativas, ventana parcial y totalmente fuera de pantalla y preferencia del principal en empate. El lanzador calcula desde el monitor del cursor; la recuperación usa el evento de pantalla existente y solo toca formularios de MacDock. Dock, barra e isla siguen el monitor principal.

El equipo expuso un monitor de 1536×864 en Windows 11. **PENDIENTE:** segundo monitor físico, reorganización real, DPI mixto real y Windows 10. No se añadió un panel informativo de pantallas.

## LN1 + AJ1 (paquete final)

Paquete construido el 2026-12-09 a las 19:05 (hora local) con C# 5, .NET 4 y x64; avisos como errores. Incluye LN1 (herramientas del sistema solo en la búsqueda del lanzador) y AJ1 (sin parpadeo medido en Ajustes). Los ZIP de D1 se conservaron en `Releases\anteriores\` con sufijo `-D1`. Los cuatro archivos del instalador se extrajeron del ZIP sin ejecutar ninguno. Se verificó el SHA-256 de cada copia contra su origen. `Start-MpScan` no marcó nada, pero la reacción real al instalar sigue **NO VERIFICADA**.

| Archivo | Bytes | Fecha local | SHA-256 |
|---|---:|---|---|
| `dist\Instalar MacDock.exe` y `dist\Desinstalar MacDock.exe` | 1027072 cada uno | 2026-12-09 19:05:22 | `9DEBEF241EEDC789E1F0C6EC16A16876737719AF14481068CBFDE1FDFBFB285F` |
| `dist\LEEME.txt` | 5871 | 2026-12-09 10:30:32 | `66DDEF70E950C894C0A91F1C334B85B38FD474DABC2997986381071A730CC7EE` |
| `dist\Inter-licencia-OFL.txt` | 4377 | 2026-11-24 10:59:56 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |
| `Releases\MacDock-Portable.zip` | 448379 | 2026-12-09 19:05:27 | `D305E5C89010AAE7DAD757DFEC77582CB713863F5F9DC0E912D3573701FCE295` |
| `Releases\MacDock-Instalador.zip` | 896382 | 2026-12-09 19:05:27 | `37239A81629A46D1A5356828E799B0CA583D750AB1733B9FA9EC996D0B2559E3` |

Los ZIP de D1 conservados: `MacDock-Portable-D1.zip` en `Releases\anteriores\` con SHA-256 `1C379BB3B8CEDCA1ECEC7D997C7D355DF1999E5B4D10BA633AA02CB8F7452C2C` y `MacDock-Instalador-D1.zip` con `0AE6C57094C50015AD5347E18FAE11690161E30D3D9C4572E6ABE6D603E4B3FA`.

## S-A: fluidez del Dock (PERF1) y cierre de periféricos (BH1-R)

Banco de fotograma `tools/Perf1Bench.cs`, compilado solo con `PERF_TEST` y activado con `MACDOCK_TEST_PERF1`; el binario normal no lo incluye. Mide con `Stopwatch` las fases de `Render` (limpiar, fondo, iconos y texto, tooltip, `Present`) sin timers ni hooks nuevos. Barrido de ida y vuelta de la lupa a ~60 Hz (180 fotogramas) y 60 de hover fijo por caso; 240 fotogramas por caso, 1 440 en total. Seis casos: magnificación 1,8 y 2,5; DPI 100/125/150 %; 12 y 20 elementos con iconos sintéticos de 128x128. Ventana creada sin mostrar: no cubre `UpdateLayeredWindow` real, arrastre, minimizar ni Genie.

p95 del fotograma y fase de iconos, mediana de dos series (antes `82addf1` / después `9fd53be`), en ms:

| Caso | Antes | Después | Iconos antes -> después |
|---|---:|---:|---|
| 1,8 - 100 % - 12 | 20,5 | 17,2 | 11,9 -> 6,5 |
| 1,8 - 125 % - 20 | 39,8 | 32,1 | 23,9 -> 14,7 |
| 1,8 - 150 % - 20 | 48,8 | 39,7 | 28,1 -> 18,6 |
| 2,5 - 125 % - 20 | 43,9 | 36,3 | 25,9 -> 17,5 |
| 1,8 - 125 % - 12 | 27,0 | 23,1 | 14,9 -> 10,0 |
| 2,5 - 100 % - 20 | 34,3 | 27,4 | 20,2 -> 13,3 |

p95 mejora entre el 14 y el 20 %; la fase de iconos, entre el 39 y el 45 %.

| Criterio de la fase A | Estado | Evidencia |
|---|---|---|
| p95 <= 8 ms y ningún fotograma > 16 ms a 125 % con 20 elementos | FALLIDA | 32,1 ms de p95 y 34,5 ms de máximo. La mejora es real pero no alcanza la meta; el coste dominante sigue siendo escalar 20 iconos por fotograma. |
| Toda tarea del hilo UI con máximo > 4 ms pasa a menor frecuencia o a tarea de un solo uso | PENDIENTE | El banco mide el fotograma completo, no cada tarea; no se movió ninguna tarea de frecuencia. |
| Caché de iconos (`39beb24`) | SUPERADA, conservada | El icono se preescala una vez por paso de 4 px y se dibuja casi 1:1 con bilineal (la superficie ya usa alta calidad para el resto). Elimina el escalado del original en cada fotograma. |
| Superficie premultiplicada directa | FALLIDA, revertida | 439 407 px distintos en los 18 fotogramas de referencia (delta máximo 8 por canal) en todo el material translúcido; cambia el aspecto y no se conservó. |
| Calidad adaptativa, región activa, tooltip cacheado, widgets y tirones del hilo UI | PENDIENTE | No se implementaron; no hay medición que las justifique. |
| Aspecto | SUPERADA en comparación | 18 fotogramas (100/125/150 %, claro/oscuro, reposo/lupa/tooltip) contra `82addf1`: 1 282 327 px distintos, delta máximo 224, solo en bordes de icono por la cuantización del escalado; a 2x no se aprecia diferencia. |
| Reposo | SUPERADA | 3 x 60 s: 32,10 -> 33,24 MiB Private, CPU 0,000 % tras el arranque (primera muestra 0,313 %), 521-537 handles y 11 hilos. Referencia de R3: 33,72 MiB, 533 handles. |

### BH1-R: cierre de periféricos

| Corrección | Estado | Evidencia |
|---|---|---|
| Limitar anillos y ordenar (`8b379ff`) | SUPERADA en banco | Máximo tres anillos y resumen +N en el Dock; el cuadro sigue mostrando todos. Orden estable (vigentes primero, luego por nombre) y los ocultos no cuentan. Prueba `MACDOCK_TEST_BH1R` con 3 y 40 dispositivos. |
| Completar popup y estados (`0e00b46`) | SUPERADA en banco | La selección del cuadro sigue al dispositivo al cambiar el orden; el cuadro se cierra sin visibles; ocultar o renombrar recompone el Dock sin esperar al refresco de 5 minutos. |
| Optimizar recursos gráficos (`27bca55`) | SUPERADA en banco | Rayo en caja unitaria reutilizada y pinceles de anillo y glifo cacheados: 2 000 anillos sin handles GDI nuevos y 40 pinceles como máximo. |
| Validación y correcciones de ajustes (`9fd53be`) | SUPERADA en banco | Ajustes ofrece "Mostrar" cuando quedan periféricos ocultos (antes no había vuelta) y la lista visible se limpia al apagar la fuente. |
| Regresión BH1 completa | SUPERADA en banco | Modelo, dibujo, popup, 60 aperturas, conexiones, 40 periféricos y reposo con y sin el grupo, con el código final. |

NO VERIFICADO: lupa, arrastre, minimizado y genie con ventana real; periféricos Bluetooth reales (el equipo solo expone la batería ACPI); clic físico en +N y en el cuadro; multimonitor físico; Windows 10. El reposo del grupo en el banco (+0,56 MiB con periféricos) no es una medida del equipo real.
## PERF2: segunda pasada de fluidez del Dock

Mismo banco `tools/Perf1Bench.cs` (solo con `PERF_TEST`), ahora con reloj, periféricos (3 anillos y `+N`), `MeasureString` y `Push` separados, y con el p95 de los 180 fotogramas en movimiento aparte de los 60 de hover fijo. Dos series por caso; se muestran los dos valores. Escenario: 4 periféricos, 8 casos, 240 fotogramas cada uno.

| Caso (lupa - DPI - elementos) | Antes p50 / p95 | Ahora p50 / p95 | p95 movimiento | Fondo | Iconos | Presentar |
|---|---|---|---:|---:|---:|---:|
| 1,8 - 100 % - 12 | 12,5-13,5 / 18,2-19,5 | 8,9 / 11,6-12,2 | 11,7-12,1 | 1,2 | 4,5-5,0 | 1,8 |
| 1,8 - 100 % - 20 | 17,4-17,8 / 22,8-24,0 | 11,9-12,4 / 15,0-15,5 | 15,3-15,6 | 1,4-1,5 | 7,0-7,5 | 2,4 |
| 1,8 - 125 % - 12 | 19,5-20,1 / 26,2-26,8 | 12,9 / 19,0 | 19,0 | 1,8 | 7,0 | 2,7 |
| 1,8 - 125 % - 20 | 25,6-26,8 / 33,2-34,0 | 18,3-18,5 / 21,2-22,1 | 21,7-22,4 | 2,2-2,3 | 10,3-10,4 | 3,5-3,6 |
| 1,8 - 150 % - 12 | 26,0-26,4 / 35,3 | 18,4 / 28,1 | 28,7 | 2,6 | 10,1 | 4,1 |
| 1,8 - 150 % - 20 | 31,5-36,7 / 93,5-105,0 | 24,4-24,8 / 32,2-33,0 | 32,4-33,2 | 4,2 | 14,0 | 4,2-4,3 |
| 2,5 - 100 % - 20 | 19,8-20,3 / 28,3-30,0 | 16,0 / 22,9 | 24,1 | 1,8 | 9,3 | 3,3 |
| 2,5 - 125 % - 20 | 28,1-31,1 / 38,2-41,3 | 22,3-23,9 / 26,0-29,1 | 26,5-26,7 | 2,6-2,8 | 13,0-13,9 | 4,3 |

ms por fotograma. `MeasureString` quedó por debajo de 0,005 ms de media (no es palanca). Reparto del fotograma actual: limpiar 0,2-0,6; fondo 1,2-4,2; iconos 4,5-14,0; reloj 0,3-0,5; periféricos 0,5-0,7; tooltip 0,3-0,5; copia y presentación 1,8-4,3. La presentación a la ventana en capas copia `Ancho x Alto x 4` bytes por fotograma: 0,65 a 1,72 MB (20-37 MB/s a 30 fps); es un 12-18 % del total. El resto es GDI+ en CPU, dominado por escalar y componer los iconos.

| Criterio PERF2 | Estado | Evidencia |
|---|---|---|
| p95 <= 16 ms y ningún fotograma > 24 ms a 125 %, 20 elementos, lupa 1,8 y 2,5 | FALLIDA | 21,2-22,1 ms (1,8) y 26,0-29,1 ms (2,5). A 100 % sí se cumple (15,0). El máximo baja de 35-41 ms a 31 (1,8) y 33-57 (2,5): tampoco entra en 24. La fase dominante siguen siendo los iconos (10-14 ms). |
| Calidad adaptativa (Bilinear/HighSpeed al moverse y repintado final completo) | SUPERADA, conservada | p95 33,2-34,0 -> 21,2-22,1 (1,8/125/20) y 38,2-41,3 -> 26,0-29,1 (2,5); 32-36 %. El fotograma final usa las mismas llamadas que antes; comparar dos corridas del mismo binario da 259 px de diferencia (reloj) frente a 253 px del cambio, así que no hay diferencia atribuible. Fotograma en movimiento contra el completo: 6 468 px, delta 78. |
| Presentación con superficie directa premultiplicada | FALLIDA, no reintentada | El rechazo de PERF1 no era de tiempo: 439 407 px distintos en los 18 fotogramas (delta máximo 8), todo el material translúcido. Reintentarla exige replicar la premultiplicación de `GetHbitmap` byte a byte; no se pudo verificar en esta sesión, así que no se cambió el aspecto. |
| Evitar DC y HBITMAP por fotograma con una superficie persistente | PENDIENTE | No implementado: la conversión propia no se pudo comprobar contra `GetHbitmap` (el canal alfa no se lee de vuelta con `FromHbitmap`). Coste actual medido: 1,8-4,3 ms por fotograma y 0,65-1,72 MB copiados. |
| Área sucia con `UpdateLayeredWindowIndirect` | PENDIENTE | No implementado. Con la lupa quieta no hay renders (ver abajo), y en movimiento cambia casi toda la barra; no hay medida que justifique el riesgo. |
| Omitir fotogramas redundantes | SUPERADA, ya estaba | El tick compara cursor, `mag`, `magX`, rebote y arrastre, y no renderiza si no cambió nada (10 fotogramas de gracia). No se añadió código. |
| Tooltip y widgets | PENDIENTE | `MeasureString` < 0,005 ms y el tooltip completo 0,3-0,5 ms; no llega al 15 %. |
| Tirones de tareas del hilo de interfaz | PENDIENTE | No se auditó `SlowTick`; la suite L1 terminó sin excepción y el Dock sigue con 8 timers. |
| Medición real con `Diagnostico=1` | PENDIENTE | No implementada. |
| Aspecto | SUPERADA con reserva | 18 PNG de reposo, lupa y tooltip a 100/125/150 %, claro/oscuro; la diferencia entre corridas (259 px, delta 224) es del reloj, no del cambio. En movimiento la diferencia es la declarada (6 468 px, delta 78). |
| Memoria y handles | SUPERADA | Reposo 3 x 60 s: 32,06 -> 33,80 MiB (cierre 34,55), CPU 0,000 % salvo una muestra de 0,313 %, 532-538 handles, 11 hilos. 60 ciclos de la suite: 684 -> 685 handles, Private 34,97 -> 36,30 MiB y estable. |

BUILDS A/B (normales, sin `PERF_TEST`, mismo `csc` y parámetros que `build.ps1`, no ejecutados):

| Build | Origen | SHA-256 | Bytes | Ruta |
|---|---|---|---:|---|
| A | `82addf1` | `7C872D6DA3F4867AA8A9675AF1E2E66CEBDE06FC3CE062B1A69F0C3E4A66A2D9` | 1 053 184 | `%TEMP%\opencode\PERF2\AB\A\MacDock.exe` |
| B | `99cdfa5` | `CCD0008711295C6F49DEFC52CE859F5C74B1D7094221EB16769BD7C3EFCBCA59` | 1 057 280 | `%TEMP%\opencode\PERF2\AB\B\MacDock.exe` |

Para comparar a mano, uno cada vez con `--datos` propio: pasar el ratón de un extremo al otro del Dock con la lupa; dejar el ratón quieto sobre un icono (fotograma final); abrir y cerrar una app para ver el rebote. Defender no marcó ninguno de los dos.

NO VERIFICADO: 144 Hz, multimonitor físico, escritorio real y Windows 10; lupa con ventana visible y `UpdateLayeredWindow` real (el banco crea la ventana sin mostrar); ningún clic físico. La suite L1 terminó con código 0 y sin excepción.