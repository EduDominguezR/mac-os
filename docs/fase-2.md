# Verificación de la Fase 2

El objetivo de memoria privada en reposo es 25–35 MB. Para comparar las compilaciones se usa el mismo equipo y perfil de usuario, sin paneles abiertos. Tras 20 segundos de estabilización, se toman tres series consecutivas de 60 muestras, una por segundo. Se registra la mediana y el rango de memoria privada y conjunto de trabajo (MiB), objetos GDI y USER, handles, hilos y CPU del proceso. La CPU se expresa como porcentaje de la capacidad lógica total del equipo.

Las pruebas de apertura y cierre se hacen por separado, en un proceso de prueba WinForms con datos temporales. Sus cifras no representan el consumo del ejecutable instalado. La base se toma tras el calentamiento y se vuelve a medir con la ventana cerrada tras 5, 10, 15 y 20 ciclos.

## Spotlight, Finder y ControlCenter

- Spotlight: 44 casos del calculador y cuatro consultas de integración. Pasaron el ranking sin tildes, la carga y poda de recientes y Ctrl+C. En 20 ciclos: 30,45 a 30,57 MiB; GDI 60, USER 19 a 20 y 526 handles, sin aumento progresivo.
- Finder: iconos, lista, favoritos, etiquetas persistentes, columnas, galería con miniatura PNG, búsqueda por nombre, tipo, fecha y ámbito, y cancelación. En 20 ciclos de la ventana: 34,93 a 34,84 MiB, GDI 68 a 71, USER 20 y handles 568 a 573 (566 del ciclo 5 al 15). En otra serie de 20 ciclos, cada apertura recorrió columnas, galería, búsqueda y etiquetas antes de cerrar: 34,41 a 35,25 MiB, GDI 68 a 71, USER 20 a 22 y handles 572 a 580 (pico de 585 en el ciclo 10).
- ControlCenter: se comprobó que perder la captura cancela el arrastre del deslizador y que Escape cierra la ventana. En 20 ciclos: 29,11 a 30,89 MiB, GDI y USER en 20, handles 531 a 535 (rango de los controles intermedios: 535–546).

## SETTINGS-01

Ajustes ya agrupa sus opciones y guarda los cambios sin reiniciar. Se comprobó la navegación por las siete secciones de opciones, la lectura no destructiva de Almacenamiento, la búsqueda sin tilde, el selector de duración del indicador y la persistencia del selector y del modo claro/oscuro automático en un `config.ini` temporal. No se agregaron claves ni se cambió su formato. En 20 ciclos tras seis aperturas de calentamiento, la memoria privada pasó de 27,28 a 27,41 MiB; GDI de 27 a 28 (rango 27–30), USER quedó en 16 y los handles en 358.

Se revisaron dos capturas al 50 % por panel (claro y oscuro), sin conservarlas. Se confirmó la apertura de los paneles de Wi-Fi, Bluetooth y salidas de audio sin cambiar conexiones. En Ajustes, el selector queda alejado del texto en una búsqueda con un solo resultado; su funcionamiento y persistencia sí se comprobaron.

## Compilación e instalación

`build.ps1` terminó con código 0 y sin advertencias del compilador x64. Defender completó un examen personalizado de `build/MacDock.exe` sin detecciones (firmas 1.463.558.0). Se cerró MacDock limpiamente y se reemplazó su ejecutable sin elevación de permisos. El respaldo anterior es `%LOCALAPPDATA%\MacDock\MacDock.20261201-205224-467.exe.bak`.

SHA-256 verificado en el ejecutable del proceso instalado: `139CF1E73F110A69BC67554E91FA7676A9E2DD97B7A9455500BF11D26E41F853`.

## Reposo: 3 × 60 segundos por compilación

Cada celda indica mediana [mínimo–máximo]. «CPU 60 s» es la media de la serie completa; la columna anterior resume las 60 muestras de CPU.

| Serie | Privada (MiB) | WS (MiB) | GDI | USER | Handles | Hilos | CPU (%) | CPU 60 s (%) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Antes 1 | 31,006 [30,652–38,996] | 8,605 [0,945–50,324] | 70 [70–83] | 39 [39–51] | 589 [583–756] | 18 [13–25] | 0,197 [0–8,006] | 0,9244 |
| Antes 2 | 37,934 [37,895–38,215] | 12,613 [10,590–15,098] | 77 [77–77] | 44 [44–46] | 734 [729–746] | 16 [15–22] | 0 [0–0,969] | 0,1204 |
| Antes 3 | 38,031 [37,637–38,773] | 7,473 [1,129–18,621] | 77 [77–77] | 44 [43–47] | 725 [707–729] | 18 [11–19] | 0 [0–8,604] | 0,5859 |
| Después 1 | 30,598 [30,211–30,910] | 36,758 [36,195–37,098] | 63 [63–63] | 32 [32–33] | 574 [571–580] | 16 [13–17] | 0 [0–0,586] | 0,0228 |
| Después 2 | 31,254 [30,910–31,473] | 37,465 [37,105–37,852] | 63 [63–63] | 32 [32–32] | 573 [569–573] | 13 [9–13] | 0 [0–0,390] | 0,0326 |
| Después 3 | 31,996 [31,512–32,563] | 38,320 [37,867–38,898] | 63 [63–63] | 32 [32–32] | 570 [569–570] | 11 [9–11] | 0 [0–0,394] | 0,0325 |

La mediana de las tres medianas de memoria privada pasó de 37,934 a 31,254 MiB. El rango total pasó de 30,652–38,996 a 30,211–32,563 MiB: todas las muestras del binario nuevo quedaron dentro del objetivo. El conjunto de trabajo subió. La primera serie anterior al reemplazo muestra un cambio de nivel tanto en memoria como en handles. Se conserva la serie completa; el resultado no atribuye las diferencias a una sola modificación del código.

## NO VERIFICADO

- BatteryHub y dispositivos de `--battery-probe`: no se encontró la implementación ni el parámetro. No se añadieron.
- Windows 10, DPI reales de 100/125/150 %, varios monitores, suspensión y reanudación, y parpadeo. La escala de prueba de 1,25 no sustituye al DPI real.
- Bluetooth/GATT, PnP, XInput, cambio real de la salida de audio y demás controles de hardware no ejercitados. Tampoco se comprobó Ctrl+Enter en Spotlight, el índice de Windows, Quick Look ni las acciones destructivas de Almacenamiento.
- Los 20 ciclos de Finder con cambios de modo miden el recorrido combinado, no series aisladas para cada modo. No constituyen una prueba prolongada de fugas; tampoco los ciclos de ControlCenter.
