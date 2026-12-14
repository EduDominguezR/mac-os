# Configuración

`config.ini` vive en `%LOCALAPPDATA%\MacDock\` y se escribe desde el código
(`Config.Save()`, `src/Dock.cs`). Los valores por defecto de esta página salen de `src/Dock.cs`
(compilación `110a0a0`, 12/12/2026), no de la memoria. Se puede editar a mano con el dock cerrado;
después hay que reiniciarlo. Para no tocar la instalación real, cualquier copia de `MacDock.exe`
acepta `--datos <carpeta absoluta>` y usa esa carpeta como si fuera `%LOCALAPPDATA%\MacDock`.

## General

| Clave | Valores | Defecto | Dónde se cambia |
|---|---|---|---|
| `AutoRefresh` | 0/1 | 0 | Ajustes → General |
| `AppNap` | 0/1 | 0 | Ajustes → General |
| `HotCorners` | 0/1 | 0 | Ajustes → General |
| `DesktopMenu` | 0/1 | 0 | Ajustes → General |
| `BatteryHub` | 0/1 | 1 | Ajustes → General → Batería de periféricos |
| `AutoTheme` | 0/1 | 0 | Ajustes → General → Modo claro/oscuro automático |
| `LightFrom` / `DarkFrom` | `hh:mm` | `07:00` / `18:30` | Ajustes → General |
| `HideTaskbar` | 0/1 | 1 | Ajustes → General |
| `ReserveSpace` | 0/1 | 0 | Ajustes → Dock |
| `PerifericosDock` | 0/1 | 1 | Ajustes → General → Batería de periféricos |
| `PerifericosIsla` | 0/1 | 1 | Ajustes → General → Batería de periféricos |
| `PerifericosCentro` | 0/1 | 0 | Ajustes → Centro de Control |
| `PerifericosPorcentaje` | 0/1 | 1 | Ajustes → General |
| `PerifericosLado` | 0-1 | 1 | Ajustes → General |
| `PerifericosColor` | 0-8 | 0 | Ajustes → General |
| `PerifericosForma` | 0-1 | 0 | Ajustes → General |
| `BatteryHubDevice` | `id|nombre` | — | Menú del Centro de Control (renombrar u ocultar) |

## Dock

| Clave | Valores | Defecto | Dónde se cambia |
|---|---|---|---|
| `IconSize` | 40 / 48 / 60 | 48 | Ajustes → Dock → Tamaño de los iconos |
| `Magnification` | 1,0-3,0 aprox. | 1,8 | Ajustes → Dock → Ampliación |
| `Magnify` | 0/1 | 1 | Ajustes → Dock → Efecto lupa |
| `AutoHide` | 0/1 | 1 | Ajustes → Dock |
| `LanzadorEnDock` | 0/1 | 1 | Ajustes → Dock |
| `InicioEnDock` | 0/1 | 1 | Ajustes → Dock |
| `LanzadorCategorias` | 0/1 | 1 | Ajustes → Dock |
| `Clock12h` | 0/1 | 0 | Ajustes → Barra superior |

## Barra superior e isla

| Clave | Valores | Defecto | Dónde se cambia |
|---|---|---|---|
| `MenuBar` | 0/1 | 1 | Ajustes → Barra superior |
| `MenuBarAutoHide` | 0/1 | 0 | Ajustes → Barra superior |
| `BarraMinima` | 0/1 | 0 | Ajustes → Barra superior |
| `MenuSistemaCompacto` | 0/1 | 1 | Ajustes → Sistema |
| `LanzadorEnBarra` | 0/1 | 0 | Ajustes → Barra superior |
| `Isla` | 0/1 | **0** | Ajustes → Isla dinámica |
| `IslaMedia` / `IslaBateria` / `IslaLetras` | 0/1 | 0 / 0 / 0 | Ajustes → Isla dinámica |
| `IslaClima` | 0/1 | 0 | Ajustes → Isla dinámica → Clima |
| `IslaCiudad` | texto | vacío | Ajustes → Isla dinámica → Clima |
| `IslaTamano` | 0-2 | 1 | Ajustes → Isla dinámica |
| `IslaOjos` | 0-3 | 0 | Ajustes → Isla dinámica |
| `IslaParpadeo` | 0/1 | 0 | Ajustes → Isla dinámica |
| `IslaReposo` | 0-1 | 0 | Ajustes → Isla dinámica |
| `IslaBrillo` / `IslaVidrio` / `IslaBrilloCaratula` | 0/1 | 1 / 1 / 1 | Ajustes → Isla dinámica |
| `IslaModo` | 0-2 | 0 | Ajustes → Isla dinámica |
| `IslaPosicion` | 0/1 | 0 | Ajustes → Isla dinámica |
| `IslaSeparacion` | 4-16 | 8 | Ajustes → Isla dinámica |
| `IslaAncho` | 0-2 | 1 | Ajustes → Isla dinámica |
| `IslaEscala` | 80-130 | 100 | Ajustes → Isla dinámica |
| `IslaTema` | 0-2 | 0 | Ajustes → Isla dinámica |
| `IslaAnimaciones` | 0-2 | 1 | Ajustes → Isla dinámica |
| `IslaMovible` | 0/1 | 1 | Ajustes → Isla dinámica |
| `IslaDX` / `IslaDY` | px a 96 DPI | 0 / 0 | Arrastrar la isla; doble clic para restablecer |
| `IslaPanelHoy` / `IslaPanelSistema` | 0/1 | 1 / 1 | Ajustes → Isla dinámica |
| `IslaRecordarPanel` / `IslaUltimoPanel` | 0/1 · 0-1 | 1 / 0 | Ajustes → Isla dinámica |
| `IslaUmbralBateria` | 5-75 | 20 | Ajustes → Isla dinámica |
| `IslaAvisoSeg` | 2-10 | 4 | Ajustes → Isla dinámica |
| `IslaPrioridad` | 0-1 | 0 | Ajustes → Isla dinámica |
| `IslaAutoContraer` / `IslaAutoContraerSeg` | 0/1 · 1-60 | 0 / 5 | Ajustes → Isla dinámica |
| `IslaExpandirHover` / `IslaExpandirHoverMs` | 0/1 · 150-1500 | 0 / 350 | Ajustes → Isla dinámica |
| `IslaExpandirEventos` | 0/1 | 0 | Ajustes → Isla dinámica |

## Animaciones y apariencia

| Clave | Valores | Defecto | Dónde se cambia |
|---|---|---|---|
| `AnimVentanas` | 0/1 | 0 | Ajustes → Animaciones (interruptor general) |
| `AnimAbrirScale` | 0/1 | 1 | Ajustes → Animaciones |
| `AnimMinGenie` | 0/1 | 1 | Ajustes → Animaciones |
| `AnimGenieVel` | 0 Normal 500 ms · 1 Rápida 350 ms · 2 Muy rápida 250 ms | -1 (290 ms) | Ajustes → Animaciones |
| `AnimCerrarScale` | 0/1 | 1 | Ajustes → Animaciones |
| `VistaPrevia` | 0/1 | 1 | Ajustes → Animaciones |
| `VolumeHud` | 0/1 | 0 | Ajustes → Apariencia |
| `VolumeHudStyle` | 0 segmentos · 1 continua | 0 | Ajustes → Apariencia |
| `VolumeHudPosition` | 0 sobre el dock · 1 centro | 0 | Ajustes → Apariencia |
| `VolumeHudDurationMs` | ms | 1500 | Ajustes → Apariencia |

## Centro de Control, lanzador y Finder

| Clave | Valores | Defecto | Dónde se cambia |
|---|---|---|---|
| `CentroEstilo` | 0 Clásico · 1 Cápsulas | 0 | Ajustes → Centro de Control |
| `CentroVidrio` | 0/1 | 1 | Ajustes → Centro de Control |
| `CentroVidrioIntensidad` / `CentroVidrioDesenfoque` | 0-100 | 65 / 35 | Ajustes → Centro de Control |
| `CentroPiezas` | máscara | 1023 | Editor del Centro de Control |
| `CentroOrden` / `CentroTamanos` | texto | orden y tamaños por defecto | Editor del Centro de Control |
| `LanzadorTeclaWin` | 0/1 | **0** | Ajustes → Lanzador |
| `LanzadorAtajo` | 0-3 | 1 | Ajustes → Lanzador |
| `LanzadorBuscadorWeb` | 0-3 | 0 | Ajustes → Lanzador |
| `LanzadorHerramientas` | 0/1 | **0** | Ajustes → Lanzador |
| `LanzadorAncladosIniciales` | 0/1 | 0 | Ajustes → Lanzador |
| `LanzadorVidrio` | 0/1 | 0 | Ajustes → Lanzador |
| `LanzadorVidrioIntensidad` / `LanzadorVidrioDesenfoque` | 0-100 | 65 / 35 | Ajustes → Lanzador |
| `LanzadorEsquina` | 0-4 | 0 | Ajustes → Lanzador |
| `UseFinder` | 0/1 | 1 | Ajustes → Spotlight y Finder |
| `FinderDefaultView` | 0 lista · 1 iconos | 0 | Ajustes → Spotlight y Finder |
| `FinderHidden` | 0/1 | 0 | Ajustes → Spotlight y Finder |
| `Spotlight` | 0/1 | 1 | Ajustes → Spotlight y Finder |
| `SpotlightHistory` | 0/1 | 1 | Ajustes → Spotlight y Finder |
| `QuickLookExplorer` | 0/1 | 0 | Ajustes → Spotlight y Finder |

## Diagnóstico y pruebas

- `Diagnostico=1` activa el registro. En `error.log` aparecen los eventos de diagnóstico y, al
  cerrar y cada 5 minutos, una línea por ventana de fotogramas: p50, p95, máximo, cuántos superan
  16 y 24 ms, escala y DPI. Ejemplo real medido en el banco:
  `Fotogramas (prueba): n=512 p50=12.72 p95=13.59 max=15.58 ms; >16=0 >24=0; escala=1.25 dpi=120`.
  Con `Diagnostico=0` no se crea el anillo ni se llama a `Stopwatch` (medido en `docs/PERF4.md`).
- `--datos <carpeta>` usa una carpeta de datos aislada y rechaza la carpeta real de instalación.
- Claves citadas en documentación anterior: todas existen en `Config.Save()`; el interruptor
  general de animaciones es `AnimVentanas` (no existe una clave `Animaciones`). Las claves del
  editor del Centro (`CentroPiezas`, `CentroOrden`, `CentroTamanos`) son cadenas internas: se
  cambian desde el editor, no a mano.
