<div align="center">

<img src="docs/img/carpeta.png" width="88" alt="Icono de MacDock">

# MacDock

**Un Dock estilo macOS para Windows 10 y 11, escrito en C# y sin programas pesados.**

`Windows 10/11 x64` · `.NET Framework 4` · `MIT` · `Candidato 1.0`

[Qué es](#qué-es-y-qué-no-es) · [Galería](#galería) · [Funciones](#funciones) · [Rendimiento](#rendimiento) · [Instalación](#instalación) · [Preguntas](#preguntas-frecuentes)

| Tema claro | Tema oscuro |
|---|---|
| <img src="docs/img/dock-claro.png" alt="Dock de MacDock en tema claro" width="100%"> | <img src="docs/img/dock-oscuro.png" alt="Dock de MacDock en tema oscuro" width="100%"> |

</div>

---

## Índice

- [Qué es y qué no es](#qué-es-y-qué-no-es)
- [Galería](#galería)
- [Funciones](#funciones)
- [Rendimiento](#rendimiento)
- [Instalación](#instalación)
- [Desinstalar](#desinstalar)
- [Seguridad y Defender](#seguridad-y-defender)
- [Atajos](#atajos)
- [Preguntas frecuentes](#preguntas-frecuentes)
- [Compilar desde el código](#compilar-desde-el-código)
- [Estado y límites](#estado-y-límites)
- [Créditos y licencia](#créditos-y-licencia)

## Qué es y qué no es

MacDock es **un solo programa** hecho en C# con el compilador que ya trae Windows (.NET Framework
4 y WinForms). No usa Electron, ni Rainmeter, ni programas de terceros, y **no inyecta código en
otras aplicaciones**: dibuja sus propias capas por encima del escritorio y usa la configuración
oficial de Windows.

- **Es** un Dock con lupa, pilas, vista previa de ventanas, barra superior, isla dinámica, Centro de
  Control, lanzador, Finder, Spotlight y Quick Look.
- **No es** software de Apple ni una copia de macOS. Es un proyecto independiente, no afiliado ni
  respaldado por Apple. No usa imágenes, fuentes ni iconos de Apple: los iconos de prueba, el cursor
  y los fondos son dibujos propios o software libre.
- Parte del trabajo original de [Cristhianmcc/macdock](https://github.com/Cristhianmcc/macdock)
  (licencia MIT). Este repositorio lo amplía con isla dinámica, Centro de Control, lanzador,
  lupa, batería de periféricos y un largo etcétera.

## Galería

Capturas de un proceso aislado con datos de prueba; dispositivos y apps son ficticios.

| Dock con lupa y tooltip | Lanzador con búsqueda |
|---|---|
| <img src="docs/img/dock-lupa.png" alt="Dock con la lupa activa y el tooltip del icono"> | <img src="docs/img/lanzador.png" alt="Lanzador con la cuadrícula de apps y buscador"> |
| **Centro de Control, estilo Clásico** | **Centro de Control, estilo Cápsulas** |
| <img src="docs/img/centro-clasico.png" alt="Centro de Control con el estilo clásico"> | <img src="docs/img/centro-capsulas.png" alt="Centro de Control con cápsulas"> |
| **Batería de periféricos** | **Ajustes de MacDock** |
| <img src="docs/img/perifericos-popup.png" alt="Cuadro de periféricos con batería y una fila seleccionada"> | <img src="docs/img/ajustes-general.png" alt="Ajustes de MacDock, sección General"> |
| **Apariencia** | **Finder** |
| <img src="docs/img/ajustes-apariencia.png" alt="Ajustes de MacDock, sección Apariencia"> | <img src="docs/img/finder.png" alt="Finder de MacDock con archivos"> |
| **Spotlight** | **Barra superior** |
| <img src="docs/img/spotlight.png" alt="Spotlight de MacDock con resultados"> | <img src="docs/img/barra-superior.png" alt="Barra superior de MacDock"> |

## Funciones

### Dock y lupa

- Apps con sus iconos reales, efecto lupa y un punto bajo las que están abiertas.
- Rebote al abrir, clic para abrir o traer al frente, arrastrar para reordenar.
- Suelta archivos en el Dock: se abren con la app, se mueven a Descargas o Escritorio, o van a la
  Papelera (recuperables).
- Se esconde cuando una ventana lo tapa y vuelve al llevar el mouse al borde inferior.

### Vista previa y animaciones

- Vista previa de ventanas reales con miniaturas de DWM; clic para activar una, sin robar el foco.
- Animaciones de apertura, minimización Genie y cierre, activables por separado.
- **Reproducir muestra** prueba los tres efectos sin capturar ventanas abiertas; desactivadas no
  existe ni el hilo de captura ni sus temporizadores.

### Pilas

- Escritorio y Descargas como paneles agrupados por fecha, con miniaturas y buscador.
- Entra en carpetas sin salir de la pila y arrastra archivos a cualquier app.

### Barra superior e isla dinámica

- Menú del sistema, app activa, bandeja, Wi-Fi, volumen, batería y reloj.
- Barra autoocultable y menú compacto opcionales.
- **Apagada por defecto**: cápsula, ojos, parpadeo, música, clima y paneles se activan en Ajustes.
- Paneles con rueda o flechas; la isla se puede arrastrar y recordar su último panel.

### Centro de Control

- Dos estilos: **Clásico** y **Cápsulas**, con fondo de cristal opcional.
- Brillo, volumen, Wi-Fi, Bluetooth, No molestar, compartir cercano, multimedia y periféricos.
- Editor de controles con orden y tamaño; restaurar la distribución inicial.

### Lanzador

- Sustituye al menú Inicio: cuadrícula, favoritos, recientes, búsqueda y categorías.
- Opcional en el Dock, en la barra y con la tecla Windows (apagado por defecto).

### Batería de periféricos

- Anillos de batería en el Dock, la isla y el Centro, con porcentaje y rayo de carga.
- Renombra u oculta dispositivos desde el Centro de Control.

### Finder, Spotlight y Quick Look

- Finder propio con favoritos, iconos o lista, columnas, galería, búsqueda y etiquetas de color.
- Copiar, cortar, pegar, renombrar, papelera, arrastrar y soltar, y «Abrir terminal aquí».
- Spotlight (Alt + Espacio) y Quick Look (Espacio) también en el Explorador de Windows.

### Ajustes de MacDock

- Secciones de General a Lanzador, búsqueda con Ctrl+F, navegación atrás/adelante, rueda y teclado. Cada opción indica su clave de `config.ini` en [docs/CONFIGURACION.md](docs/CONFIGURACION.md).

### Windows y energía

- Plan de energía, tapa, atenuar pantalla, suspensión y umbral de ahorro, por batería y corriente.
- Restaurar cada ajuste a su valor original guardado.

## Rendimiento

Medido en un proceso aislado, `Diagnostico=0`, mediana de 3 tomas de 60 s (12/12/2026). Detalle,
condiciones y compilaciones en [docs/RENDIMIENTO.md](docs/RENDIMIENTO.md).

| Estado en reposo | Memoria privada | CPU de un núcleo |
|---|---:|---:|
| Dock solo | 33,77 MiB | 0,000 % |
| Dock con la Isla (configuración por defecto) | 35,95 MiB | 0,000 % |
| Tras abrir y cerrar el Centro de Control y el Lanzador | 41,67 MiB | 0,000 % |

En 60 ciclos de T1: Private 25,59 MiB, 273 handles y GDI/USER 31/21, sin crecimiento.

Fotograma del Dock con 20 elementos (una corrida, ruido de la máquina ±20 %):

| Escala | p95 | Máximo |
|---|---:|---:|
| 1,8x · 100 % | 14,90 ms | 18,45 ms |
| 1,8x · 125 % | 19,98 ms | 22,57 ms |
| 1,8x · 150 % | 32,00 ms | 33,77 ms |

La meta de 16 ms de p95 a 125 % **no se alcanza**; el límite está en los iconos (GDI+ filtra
siempre, ~0,25 ms por icono) y en la presentación. No se maquilla: las palancas probadas y sus
resultados están en [docs/PERF4.md](docs/PERF4.md).

## Instalación

Requisitos: **Windows 10 u 11 de 64 bits**. .NET Framework 4 ya viene con Windows; no hace falta
Visual Studio, ni administrador, ni instalar nada más.

1. Consigue el paquete del proyecto (`MacDock-Instalador.zip` o `MacDock-Portable.zip`) o genéralo
   con `build.ps1` (ver [Compilar desde el código](#compilar-desde-el-código)).
2. **Instalador:** descomprime y ejecuta `Instalar MacDock.exe`. Arranca con la sesión y ofrece el
   desinstalador. **Portable:** descomprime en una carpeta y ejecuta `MacDock.exe`.
3. El paquete se regenera al publicar cada versión, así que los hashes cambian. Compara el SHA-256
   del ejecutable con el que figura en el `LEEME.txt` del propio paquete.

## Desinstalar

- `Desinstalar MacDock.exe`, o Inicio → **Desinstalar MacDock**, o Configuración → Aplicaciones.
- Restaura los ajustes respaldados, avisa si queda alguno pendiente y conserva los respaldos. Solo
  pide administrador si tiene que recuperar los iconos de la antigua opción Carpetas azules.

## Seguridad y Defender

- El ejecutable **no está firmado digitalmente**. Los motores de reputación y de aprendizaje
  automático suelen marcar ejecutables nuevos sin firma; puede pasar con MacDock.
- Verifica siempre el SHA-256 contra el `LEEME.txt` del paquete y descarga solo de la fuente oficial.
- Si Defender bloquea el archivo, **no lo restaures, no añadas exclusiones y no desactives
  Defender**. Repórtalo a Microsoft como falso positivo con el hash y el nombre del archivo.
- MacDock no modifica archivos de Windows ni se inyecta en otras apps. El uso normal no necesita
  administrador; la restauración de iconos antiguos puede pedirlo al desinstalar.

## Atajos

| Atajo | Acción |
|---|---|
| **Alt + Espacio** | Abrir o cerrar Spotlight |
| **Espacio** | Quick Look del archivo seleccionado |
| **Mayús + clic derecho** | Menú completo de Windows |
| Esquina superior | Ver todas las ventanas |
| Esquina inferior izquierda | Mostrar el escritorio |
| **Ctrl+F** | Buscar en Ajustes de MacDock |
| Finder: **Ctrl+1 / Ctrl+2 / Ctrl+3 / Ctrl+4** | Iconos / lista / columnas / galería |
| Finder: **Ctrl+Mayús+F** | Filtros de búsqueda |
| Finder: **Ctrl+Mayús+.** | Mostrar archivos ocultos |
| **Tecla Windows** (opcional) | Lanzador, si se activa en Ajustes → Lanzador |

## Preguntas frecuentes

**¿Es seguro?**
No se inyecta en otras apps ni modifica archivos del sistema. Todo lo que cambia en Windows se
respalda y se puede restaurar desde Ajustes o el desinstalador.

**¿Por qué no cambia los menús dentro de cada app?**
Eso exige inyectar código en cada programa. MacDock prefiere capas propias y configuración oficial.

**No aparece la vista previa.**
Comprueba que la app esté abierta, que el Dock esté visible y que `VistaPrevia` no sea `0`.

**La isla no se ve.**
Viene apagada por defecto: actívala en Ajustes → Isla dinámica o pon `Isla=1` en `config.ini`.

**Al pulsar Suspender, el equipo hiberna o se apaga.**
MacDock pide la suspensión con `SetSuspendState(Suspend, false, false)`. Prueba también la
suspensión de Windows y consulta `powercfg /a`.

**¿Dónde se guardan las opciones?**
En `%LOCALAPPDATA%\MacDock\config.ini`. La tabla completa está en
[docs/CONFIGURACION.md](docs/CONFIGURACION.md).

## Compilar desde el código

No necesitas Visual Studio:

```powershell
.\build.ps1
```

El resultado queda en `dist\` y `Releases\MacDock-Instalador.zip`, con instalador, desinstalador,
LEEME y la licencia de la fuente Inter.

| Archivo | Qué contiene |
|---|---|
| `src/Dock.cs` | Dock, lupa, pilas, opciones, configuración y atajos |
| `src/DockPreview.cs` | Vista previa de ventanas con miniaturas de DWM |
| `src/WindowAnimations.cs` | Animaciones de apertura, Genie y cierre |
| `src/MenuBar.cs` | Barra superior y menú del sistema |
| `src/Island.cs` · `src/IslandWeather.cs` | Isla dinámica, paneles y clima |
| `src/ControlCenterCapsules.cs` · `src/DeviceDrawer.cs` | Centro de Control y periféricos |
| `src/Launcher.cs` · `src/LauncherSurface.cs` | Lanzador |
| `src/Finder.cs` · `src/Spotlight.cs` · `src/QuickLook.cs` | Buscador y vistas de archivos |
| `src/Stack.cs` · `src/ShellMenu.cs` | Pilas y menú del escritorio |
| `src/Ajustes.cs` · `src/AjustesControls.cs` | Ventana de Ajustes y sus controles |
| `src/Setup.cs` · `src/InstallerBackups.cs` | Instalador, desinstalador y respaldos |
| `src/WindowsPreferences.cs` · `src/PowerActions.cs` | Ajustes de Windows y energía |
| `src/BatteryHub.cs` · `src/PeripheralBattery.cs` · `src/PnpBatteryProvider.cs` | Batería de periféricos |
| `src/Native.cs` · `src/Ui.cs` · `src/RenderSurface.cs` | Interoperabilidad y dibujo |

## Estado y límites

- Candidato 1.0. El paquete se regenera en cada publicación; el manifiesto anterior
  ([docs/RC-1.0.md](docs/RC-1.0.md)) tiene hashes que ya no corresponden.
- **NO VERIFICADO:** Windows 10, multimonitor, DPI distinto de 100/125/150 %, 144 Hz, pantalla completa exclusiva, lector de pantalla, instalador y binario de publicación ejecutados.
- El Centro y el Lanzador conservan ~4,2 y ~1,5 MiB tras cerrarse; no crece en 60 ciclos ([detalle](docs/RENDIMIENTO.md)).

## Créditos y licencia

- Código: **MIT** — ver [LICENSE](LICENSE).
- Fuente **Inter** © The Inter Project Authors, licencia **SIL Open Font License 1.1**
  ([src/fonts/OFL.txt](src/fonts/OFL.txt)).
- Proyecto original: [Cristhianmcc/macdock](https://github.com/Cristhianmcc/macdock). Gracias por
  la base y por la licencia.
