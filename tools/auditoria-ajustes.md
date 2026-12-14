# P1: auditoría del menú anterior

Inventario de código, sin ejecutar los scripts ni leer perfiles o respaldos reales. Se revisaron `src/ajustes.ps1`, `src/carpetas-azules.ps1`, `src/cursor-mac.ps1`, `src/Ajustes.cs`, `src/Dock.cs`, `src/Setup.cs`, `src/SystemActions.cs`, `build.ps1`, `README.md` y `src/LEEME.txt`. Los números son los del menú antiguo. «PORTAR (acceso)» significa abrir Configuración, nunca reproducir su cambio de registro.

| # | Opción antigua | Decisión y motivo |
|---:|---|---|
| 1 | Pantalla a 60 Hz con batería | YA EXISTE: `AutoRefresh`. |
| 2 | Sin Turbo Boost con batería | PORTAR: límite configurable del procesador mediante PowrProf; 99 % no garantiza desactivar Turbo. |
| 3 | Hibernar al cerrar la tapa | PORTAR: acción configurable y filtrada por capacidades, no forzar hibernación. |
| 4 | GPU Intel para aplicaciones | PORTAR (acceso): `ms-settings:display-advancedgraphics`; sin enumerar apps ni escribir preferencias por ejecutable. |
| 5 | Programas de inicio | PORTAR (acceso): `ms-settings:startupapps`; sin modificar `StartupApproved`. |
| 6 | Menú contextual completo | BORRAR: truco COM de Explorer ya ignorado por algunas versiones; Windows tiene Mayús + clic derecho. |
| 7 | Mostrar extensiones | PORTAR: `HideFileExt` en HKCU, reversible, sin reiniciar Explorer. |
| 8 | Historial del portapapeles | PORTAR (acceso): `ms-settings:clipboard`; deja al usuario decidir si conserva historial. |
| 9 | Desactivar animaciones | BORRAR: afecta todo Windows; MacDock conserva su propio ajuste de animaciones. |
| 10 | Publicidad y sugerencias | PORTAR (acceso): `ms-settings:privacy`; no aplicar el paquete de cambios de registro. |
| 11 | App Nap | YA EXISTE: `AppNap`. |
| 12 | Prohibir apps en segundo plano | BORRAR: interruptor global invasivo; la página global ya no existe en Windows 11. |
| 13 | Xbox Game Bar sin grabación | PORTAR (acceso): `ms-settings:gaming-gamebar`; sin cambiar GameDVR. |
| 14 | Arranque sin demora | BORRAR: ajuste interno de Explorer con impacto en todos los programas de inicio. |
| 15 | Menús instantáneos | BORRAR: cambio global ajeno a los ajustes solicitados. |
| 16 | Esquinas activas | YA EXISTE: `HotCorners`. |
| 17 | Acento azul | PORTAR (acceso): `ms-settings:colors`; Windows gestiona el acento. |
| 18 | Cursor negro Mac | PORTAR (acceso): `ms-settings:easeofaccess-mousepointer`; sin generar ni sobrescribir cursores. |
| 19 | Silenciar sonidos del sistema | PORTAR (acceso): `ms-settings:sound`; sin alterar esquemas. |
| 20 | Fondo aurora | PORTAR (acceso): `ms-settings:personalization`; no generar ni establecer fondos. |
| 21 | Barra superior | YA EXISTE: `MenuBar`. |
| 22 | Suavizado de letras | BORRAR: el script desactiva ClearType por registro; no hay URI `ms-settings:` específico documentado. |
| 23 | Bloqueo con aurora | PORTAR (acceso): `ms-settings:lockscreen`; no tocar Spotlight ni imágenes. |
| 24 | Cursor más grande | PORTAR (acceso): comparte el enlace de 18. |
| 25 | Inicio limpio | PORTAR (acceso): `ms-settings:personalization-start`; sin políticas ni claves internas. |
| 26 | Explorer tipo Finder y favoritos | BORRAR: cambios en espacio de nombres y favoritos; Finder nativo se conserva. |
| 27 | Tema claro/oscuro programado | YA EXISTE: `AutoTheme`. |
| 28 | Fondo dinámico | BORRAR: `DynWall` solo usa cuatro PNG producidos por el script; no hay generador C# ni imágenes de esos periodos empaquetadas. No borrar imágenes del usuario. |
| 29 | Notificaciones tranquilas | PORTAR (acceso): `ms-settings:notifications`; sin silenciar notificaciones. |
| 30 | Ahorro automático al 40 % | PORTAR: umbral DC configurable mediante PowrProf, sin valor impuesto. |
| 31 | Atenuar, apagar y suspender por inactividad | PORTAR: tres ajustes independientes, no usar los tiempos del script ni forzar brillo adaptativo. |
| 32 | Vistas globales de Explorer | BORRAR: borra `Bags` y `BagMRU`; excede el alcance de extensiones. |
| 33 | Carpetas azules | BORRAR de la interfaz: requiere UAC y HKLM; conservar recuperación anterior hasta B. |

Los URI están en [Microsoft Learn](https://learn.microsoft.com/windows/apps/develop/launch/launch-settings). Algunas páginas requieren una versión o una característica concreta; si el Shell rechaza el URI, abrir `ms-settings:`. La página de gráficos, por ejemplo, depende de la compatibilidad del equipo. El lanzamiento correcto del URI no confirma por sí solo que Windows haya abierto la subpágina. `config.ini` no replica valores cuyo origen es Windows.

## Respaldos previos (contrato para la pasada B)

### `ajustes-respaldo.json`

En el directorio de datos de MacDock. JSON UTF-8 (`Set-Content -Encoding UTF8`, con BOM en Windows PowerShell 5.1). `ConvertTo-Json @($list) -Depth 5` escribe una matriz de objetos. El lector antiguo envuelve el objeto deserializado con `@(...)`; al migrar conviene reconocer también un objeto único, sin asumir que todo JSON sea válido. No hay versión. Se conserva la primera entrada por `id` y se restaura en orden inverso. `null` no es lo mismo que cero o cadena vacía.

| `t` | Campos exactos adicionales a `id` y `t` |
|---|---|
| `reg` | `id: "reg\|<path>\|<name>"`; `path` con `HKCU:\…`, `name` (incluye `(default)`), `existed` booleano, `kind` nombre de `RegistryValueKind` o `null`, `value` JSON escalar, matriz o `null`. Los `byte[]` se convierten en números 0–255. `existed=false` significa borrar únicamente ese valor. |
| `regkey` | `id: "regkey\|<path>"`; `path`, `existed: false`. Solo se crea para `HKCU:\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}` originalmente ausente. No aceptar borrados recursivos arbitrarios. |
| `power` | `id: "power\|<sub>\|<set>\|<dc>"` (`True`/`False` en el ID); `sub` y `set` cadenas GUID, `dc` booleano, `value` índice entero o `null`. **No guarda GUID del plan**: el script escribía `SCHEME_CURRENT`. No afirmar que el plan activo sea el original. |
| `dock` | `id: "dock\|<key>"`; `key`, `value` cadena o `null` si la línea no existía. Claves emitidas: `AutoRefresh`, `AppNap`, `HotCorners`, `MenuBar`, `AutoTheme`, `DynWall`. |
| `anim` | `id: "anim"`; `client`, `minmax` enteros obtenidos mediante `SPI_GETCLIENTAREAANIMATION` y `SPI_GETANIMATION`. |
| `lock` | `id: "lock"`; `orig` ruta al archivo fijo `bloqueo-original.jpg`, que puede faltar si falló la copia. |
| `pin` | `id: "pin\|<path>"`; `path` absoluta de la carpeta fijada. No tocar otros accesos ni enumerar rutas del usuario para este inventario. |
| `bags` | `id: "bags"`; `file` ruta al archivo fijo `vistas-carpetas-respaldo.reg`. |
| `blue` | `id: "blue"`; sin otros campos. El XML también puede existir sin marcador JSON. |

Inventario para la futura lista blanca (`CV` = `HKCU:\Software\Microsoft\Windows\CurrentVersion`; las llaves agrupan solo nombres literales):

| Ruta | Nombres escritos por el menú |
|---|---|
| `CV\Explorer\Advanced` | `HideFileExt`, `Start_Layout`, `Start_TrackDocs`, `Start_TrackProgs`, `Start_IrisRecommendations`, `Start_AccountNotifications`, `LaunchTo`, `UseCompactMode` |
| `CV\Explorer\Serialize` | `StartupDelayInMSec`, `WaitForIdleState` |
| `CV\Themes\Personalize` | `AppsUseLightTheme`, `SystemUsesLightTheme` |
| `CV\ContentDeliveryManager` | `SilentInstalledAppsEnabled`, `SoftLandingEnabled`, `SubscribedContent-{310093,338393,353694,353696}Enabled`, `RotatingLockScreenEnabled`, `RotatingLockScreenOverlayEnabled` |
| `CV\BackgroundAccessApplications`, `CV\Search` | respectivamente `GlobalUserDisabled`, `BackgroundAppGlobalToggle` |
| `CV\GameDVR`, `HKCU:\System\GameConfigStore` | respectivamente `AppCaptureEnabled`, `GameDVR_Enabled` |
| `CV\AdvertisingInfo`, `CV\Privacy`, `CV\UserProfileEngagement` | respectivamente `Enabled`, `TailoredExperiencesWithDiagnosticDataEnabled`, `ScoobeSystemSettingEnabled` |
| `CV\Notifications\Settings` | `NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND`, `NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK` |
| `CV\Notifications\Settings\Windows.SystemToast.{Suggested,HelloFace}` | `Enabled` |
| `HKCU:\Software\Microsoft\Clipboard` | `EnableClipboardHistory` |
| `HKCU:\Control Panel\Desktop` | `MenuShowDelay`, `WallPaper`, `WallpaperStyle`, `AutoColorization`, `FontSmoothing`, `FontSmoothingType` |
| `HKCU:\Control Panel\Cursors` | `Arrow`, `Help`, `AppStarting`, `Wait`, `Crosshair`, `IBeam`, `NWPen`, `No`, `SizeNS`, `SizeWE`, `SizeNWSE`, `SizeNESW`, `SizeAll`, `UpArrow`, `Hand`, `Pin`, `Person`, `CursorBaseSize`, `(default)` |
| `HKCU:\Software\Microsoft\Windows\DWM`, `CV\Explorer\Accent` | `AccentColor`, `ColorPrevalence`; `AccentColorMenu`, `StartColorMenu`, `AccentPalette` |
| `HKCU:\Software\Policies\Microsoft\Windows\Explorer` | `HideRecommendedSection` |
| `HKCU:\Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}` y `HKCU:\Software\Classes\CLSID\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}` | `System.IsPinnedToNameSpaceTree` |
| `HKCU:\AppEvents\Schemes` y `HKCU:\AppEvents\Schemes\Apps\<app>\<evento>\.Current` | solo `(default)`. `Apply-Silence` enumeraba dos segmentos; los nombres varían entre equipos. |
| `HKCU:\Software\Microsoft\DirectX\UserGpuPreferences` | nombres de valor con rutas absolutas de ejecutables; el script escribía cadenas. |
| `CV\Explorer\StartupApproved\{Run,StartupFolder}` | nombres de programas/atajos de inicio, valores binarios. No confundir con `CV\Run`, que el script leía pero no escribía. |

El menú también leía un esquema Aero en HKLM sin escribirlo. Los índices de energía corresponden a `SUB_PROC/PROC_MAX`, `SUB_BTN/LID`, `SUB_ES/ES_THR`, `SUB_VID/{VID_DIM,VID_OFF,VID_ADAPT}` y `SUB_SLP/SLP_IDLE`, todos aplicados en DC. Los GUID están en `ajustes.ps1` y, salvo el brillo adaptativo (`fbd9aa66-9553-4097-ba44-ed6e9d65eab8`), en `WindowsTuning.Options`. No reutilizar las rutas de los respaldos como argumentos ni importar archivos sin validar.

### `carpetas-azules-respaldo.xml`

Junto a `carpetas-azules.ps1`. `Export-Clixml -InputObject @($saved)` de Windows PowerShell: XML UTF-16 LE con BOM por defecto, raíz `Objs` de espacio de nombres `http://schemas.microsoft.com/powershell/2004/04`, `Version="1.1.0.1"`; objeto contenedor de matriz (`Obj`/`LST`) con dos objetos (`Obj`/`MS`), en orden `"3"`, `"4"`. Las propiedades con atributo `N` son:

- `Name`: cadena `S`; `Exists`: booleano `B`.
- `Kind`: `I32` con valor numérico `RegistryValueKind` o `Nil` si ausente.
- `Value`: `Nil` si ausente; escalar `S`, `I32` o `I64`, `BA` en base64 para bytes, o lista CLIXML de cadenas para `MultiString`, según tipo. Se lee con `DoNotExpandEnvironmentNames`. CLIXML puede usar `TN`/`TNRef` y `RefId`; no activar deserialización de tipos arbitrarios.

Destino único: vista de 64 bits de `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons`, valores `3` y `4`. Tipos admitidos por el escritor: String (1), ExpandString (2), Binary (3), DWord (4), MultiString (7), QWord (11) y None (-1). La copia se publica con `File.Move` desde `carpetas-azules-respaldo.xml.<GUID N>.nuevo`. El icono aplicado es `%PUBLIC%\MacDock\carpeta-azul.ico,0`; el ICO no es el respaldo.

### Otros archivos

- `bloqueo-original.jpg`: flujo binario original copiado por WinRT. La extensión no garantiza codificación JPEG.
- `vistas-carpetas-respaldo.reg`: exportación `reg.exe export` de `HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell`, no solo `Bags`. Formato `Windows Registry Editor Version 5.00`, UTF-16 LE con BOM, secciones entre corchetes y valores de registro, incluidas cadenas, `dword:` y `hex` con subtipos. No importarlo directamente desde una ruta tomada del JSON.
- `Setup.cs` crea además `respaldo/{advanced,personalize,search,stuckrects,contentdelivery}.reg` con `reg.exe export` y mantiene esta restauración separada. Corresponden a los cinco subárboles HKCU declarados en `Setup.BackupKeys`. La pasada A no cambia estos archivos.
- `fondo-mac.png`, `amanecer.png`, `dia.png`, `atardecer.png`, `noche.png` y `mac-flecha.cur` en `Imágenes\MacDock` son salidas, no originales. El cursor independiente solo genera el `.cur`, no crea respaldo; el menú realiza el respaldo de los valores del cursor en JSON.

`build.ps1` incrusta los dos scripts que extrae `Setup`, no `cursor-mac.ps1`. Los accesos heredados, `Setup.OpenAjustes`, `SystemActions.MacDockWindowsSettings` y `-Revertir` quedan inventariados para B. `README.md` y `src/LEEME.txt` todavía describen el menú antiguo; no son prueba de que las funciones se hayan aplicado o revertido.

### Respaldo nativo de la pasada A

`windows-settings-backup.tsv`, UTF-8 sin BOM, primera línea exacta `MacDock.WindowsTuning/1`. Cada línea posterior contiene cuatro columnas separadas por tabuladores: GUID del plan (formato `D`), ID (`processor`, `lid`, `saver`, `dim`, `display`, `sleep` o `extensions`), origen (`ac`, `dc` o `user`) y valor original decimal sin signo. `extensions` usa GUID vacío, `user`, y admite `-` para un DWORD que no existía. `saver` solo admite `dc`. Se rechazan duplicados, versiones ajenas, IDs, modos y valores no admitidos; no se modifica Windows si falla el respaldo. El desinstalador anterior aún no consume este formato: en A la restauración es individual desde **Windows y energía**.

## Compatibilidad de la recuperación nativa (pasada B)

- La restauración usa los GUID de cada registro TSV. El JSON antiguo sin GUID pide consentimiento para restaurar sus índices en el plan activo. Se procesan primero los respaldos nativos recientes, luego el menú antiguo y por último el instalador.
- El instalador nuevo escribe `setup-settings-backup.json`: matriz de registros con `t: "MacDock.Setup/1"`, `path`, `name`, `existed`, `kind` y `value`; solo los valores DWORD que él modifica. De `.reg` anteriores solo se extraen los nombres del instalador y el binario `StuckRects3\Settings`; no se importan subárboles completos.
- CLIXML de Windows PowerShell también representa ausencia con un `Obj` de metadatos (AutomationNull) o un `Ref` a ese objeto. La recuperación comprueba ambos iconos, solo cambia valores que todavía son de MacDock y solo acepta ausencia o ubicaciones de iconos en módulos conocidos de Windows. Una ruta no admitida, cambios ajenos o la cancelación de UAC conservan el XML intacto. No se pide elevación si los originales ya coinciden.
- No se desanclan favoritos con verbos no documentados ni se importa `Bags` completo. Si aparecen esas entradas, se avisa, se conservan los archivos y no se termina de desinstalar. Las copias restauradas y verificadas se renombran con sufijo `.restaurado`, en lugar de borrar recursivamente los datos.
