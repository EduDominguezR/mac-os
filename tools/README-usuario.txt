> **Ajustes de Windows:** usa **Ajustes de MacDock → Windows y energía**. El ejecutable y el ZIP comprobado en seco no incluyen el antiguo menú de scripts. Si una restauración queda pendiente, los respaldos se conservan.

<div align="center"> <img src="docs/img/carpeta.png" width="96" alt="MacDock">
MacDock

Convierte tu Windows 10/11 en algo que se ve y se siente como macOS, sin instalar programas pesados.

Dock con lupa · Vista previa de ventanas · Animaciones de apertura, Genie y cierre · Barra superior que se oculta · Finder · Spotlight · Quick Look · Más batería

~34 MB de RAM privada en reposo · CPU casi nula en reposo · Sin administrador · 100 % reversible

⬇️ Descargar el instalador · ¿Qué hace? · Novedades · Instalar · Desinstalar · Preguntas

<img src="docs/img/dock.png" alt="Dock de MacDock"> </div>
¿Qué es?

MacDock es un solo programa pequeño hecho en C# con el compilador que ya trae Windows (.NET Framework). No usa Electron, ni Rainmeter, ni programas de terceros, y no inyecta código en otras apps.

Incluye además un menú de ajustes (un script de PowerShell) que cambia la configuración de Windows para que se vea como un Mac y para que la batería dure más. Todo lo que cambia se guarda en un respaldo y se puede deshacer.

Este proyecto parte del trabajo original de Cristhianmcc/macdock (licencia MIT) y lo extiende con las novedades que se listan abajo.

⚠️ Proyecto independiente. No está afiliado ni respaldado por Apple. No usa imágenes, fuentes ni iconos de Apple: todo (iconos, cursor, fondos) está dibujado por código o es software libre.

Novedades
👁️ Vista previa al pasar el ratón
Al dejar el ratón sobre el icono de una app en ejecución (~0,4 s) aparece una tarjeta con la miniatura de sus ventanas (hasta cuatro) y su título. Funciona también con la lupa activa.
Usa las miniaturas de DWM de Windows: solo las muestra, no modifica ni captura a la fuerza las ventanas de otras apps.
No roba el foco, se cierra al salir el ratón, al usar Alt+Tab y al abrir menús, y puedes pasar del icono a la tarjeta sin que se cierre.
Clic en una miniatura para activar esa ventana; el menú contextual del icono también permite elegir una ventana por su título.
Activada por defecto. Se apaga en Ajustes de MacDock → Animaciones o con VistaPrevia=0 en config.ini; apagada, no existe ni su ventana ni su temporizador.
✨ Animaciones de ventana (opcional)

En Ajustes de MacDock → Animaciones (interruptor general, apagado por defecto):

Animación	Qué hace
Apertura	La ventana crece desde el icono de su app al abrirse.
Minimización — Genie	Al minimizar, la ventana se «succiona» hacia su icono del dock.
Cierre	Al cerrar, la ventana se reduce y se desvanece.
Velocidad del Genie: Normal (0,5 s), Rápida (0,35 s) o Muy rápida (0,25 s), con AnimGenieVel=0/1/2 en config.ini. Si no se configura, se mantiene la duración original (290 ms).

Usa **Reproducir muestra** para probar los tres efectos sin capturar ventanas abiertas.
Cada animación se activa por separado (AnimAbrirScale, AnimMinGenie, AnimCerrarScale).
Son capas dibujadas por MacDock sobre la pantalla: no modifican las ventanas ni dependen de las animaciones de Windows.
Coste: con ellas apagadas no existe hilo de captura ni temporizadores. Encendidas, MacDock refresca una imagen de la ventana activa para poder animarla: en nuestras mediciones, unos +0,7 s de CPU por minuto (~1 % de un núcleo) y +4 MiB de memoria privada.
🔝 Ocultar la barra superior
La opción «Ocultar barra superior automáticamente» (menú del dock, MenuBarAutoHide=1) esconde la barra con una animación deslizante.
Reaparece al llevar el ratón al borde superior de la pantalla y se vuelve a esconder al alejarlo.
Se mantiene fuera de las apps en pantalla completa. Desactivada por defecto.
🛡️ Estabilidad
Recuperación segura tras cierres inesperados (taskbar.marker, gamma.marker, CriticalRestore).
20 ciclos de pruebas de lupa, vista previa y animaciones sin crecimiento de objetos GDI/USER ni de handles.
El registro de diagnóstico (Diagnostico=1) viene apagado, incluido el de Suspender.
Qué incluye
🧲 Dock estilo Mac
Tus apps con sus iconos reales, efecto lupa al pasar el mouse y un puntito bajo las que están abiertas.
Rebote al abrir una app. Clic para abrir, traer al frente o minimizar. Arrastra para reordenar.
Arrastra una app al dock para fijarla, o fíjala en la barra de Windows: aparece sola.
Suelta archivos en el dock: en la Papelera se borran (se pueden recuperar), en una app se abren con ella y en Descargas o Escritorio se mueven ahí.
Se esconde solo cuando una ventana lo tapa: lleva el mouse al borde de abajo y aparece deslizándose.
La barra de tareas de Windows se oculta (vuelve sola si cierras el dock).
📚 Pilas (Stacks)
Escritorio y Descargas como pilas: un panel con tus archivos agrupados (Hoy, Ayer, Esta semana…), con miniaturas y buscador.
Entra en las carpetas sin salir de la pila, arrastra archivos a cualquier app y usa Espacio para la vista rápida.
Aviso de descargas: el icono rebota y muestra un numerito con lo nuevo.
🔝 Barra superior
<img src="docs/img/barra-superior.png" alt="Barra superior">

**Ajustes → Isla dinámica**: la cápsula, el parpadeo y los módulos están apagados por defecto. Puedes elegir entre tres tamaños y cuatro colores de ojos, con vista previa. El parpadeo dura 150 ms cada 4–8 s y se detiene al ocultar la isla o al reducir el movimiento en Windows.
- Resorte de la isla: un clic cambia de tamaño sin activar la ventana; el movimiento reducido aplica el cambio al instante. A 125 % de DPI, 20 ciclos en un proceso de prueba: memoria privada 24,781 → 26,605 MiB, GDI/USER 23/13 sin cambio y handles 322 → 323 (323 desde el ciclo 10). Apagada, antes y después de otro encendido: 26,125 → 26,148 MiB y 330 handles en ambas muestras; en reposo con ojos, CPU 0,000 % durante 10 s.
- Cápsula y reposo: en Ajustes puedes elegir ojos fijos o reloj con batería del equipo, y desactivar el brillo del contorno. Veinte ciclos de ocultar y mostrar en un proceso de prueba; la isla se ocultó al recibir el estado de pantalla completa.
- Música: cinco barras del **nivel de pico de la salida predeterminada**, no un espectro. Solo se lee en segundo plano mientras el visualizador está visible y suena música; con movimiento reducido, las barras quedan fijas. La carátula usa un brillo opcional. El panel expandido incluye controles de reproducción y volumen.
- El clima usa internet (Open-Meteo) y está apagado por defecto. En MacDock con la isla activa, sin clima ni multimedia, a 125 % de DPI y durante 10 s por modo: fija 30,02 MiB / 558 handles / 0,097 % CPU; asomar 29,90 / 558 / 0,039 %; inteligente 29,95 / 564 / 0,039 %. Base anterior: 29,93 MiB / 558 handles / 0,019 %.
- Paneles: la rueda y las flechas alternan Música y Dispositivos sin activar la cápsula. Dispositivos usa las lecturas de BatteryHub y respeta los nombres y dispositivos ocultos del Centro de Control. Puedes desactivar «Recordar el último panel». La rueda en ventanas inactivas depende del ajuste de Windows.
- Pruebas a 125 % de DPI: 20 ciclos de rueda y flechas sin cambiar el foco, Private 24,105 → 24,734 MiB y 338 handles en ambas muestras. En 20 ciclos combinados de pistas de prueba, expansión y pausa/reanudación: Private 26,691 → 28,422 MiB, GDI/USER 27/19 sin cambio, handles 486 → 446 (pico observado de 563). Apagada antes y después de volver a activarla: Private 27,805 → 27,680 MiB. El medidor respondió a un tono real y 400 redibujos de las barras expandidas asignaron 0 bytes administrados. La isla se ocultó ante una ventana real sin bordes a pantalla completa.
- «Subir» y «Bajar» cambian la prioridad de multimedia frente a un aviso de batería. «Restablecer» devuelve solo la isla a sus valores iniciales. Las opciones dependientes se atenúan cuando no se pueden usar.
- A 125 % de DPI, dos tandas de 20 aperturas y cierres del panel dejaron GDI, USER y handles sin cambios. La memoria privada subió entre 0,58 y 0,59 MiB tras cerrar; los avisos se revisaron en claro y oscuro.
- Parpadeo: 0,0054 % de CPU media del equipo en 3 tomas de 60 s (rango 0–0,0130 %; 8–10 parpadeos por toma). Se midió con la cápsula visible en un proceso aislado que habilitó el movimiento solo para la prueba; el ajuste de Windows no cambió.
- Activar la isla o sus módulos puede aumentar la memoria y la CPU. El Centro de Control y la isla comparten la lectura multimedia; la isla detiene su ecualizador al ocultarse.
- **Posición de la isla:** `IslaMovible=1` permite arrastrar el fondo de la cápsula en el monitor donde empieza el gesto. `IslaDX` e `IslaDY` guardan el desplazamiento en unidades de 96 DPI. Restablece con doble clic en el fondo o desde Ajustes. Verificado al 125 %: recorte, reapertura con el desplazamiento guardado y 60 ciclos sin crecimiento de handles, GDI ni USER.
- **Paneles Hoy y Sistema:** `IslaPanelHoy=1` e `IslaPanelSistema=1` los activan por defecto. Sin música ni dispositivos se puede alternar entre ambos con flechas o rueda. Al apagarlos, un clic no abre una cápsula vacía. Verificado al 125 %: 20 cambios de panel y 60 ciclos de apertura, cambio y cierre, con GDI y USER estables.
- **NO VERIFICADO para el arrastre:** varios monitores, DPI mixto, 150 % y pantalla completa exclusiva.
- **Barra y menú:** `BarraMinima=1` traslada el acceso al menú del sistema al Dock. `MenuSistemaCompacto=1` muestra siete opciones; con `0` vuelve el menú completo.
- **Aspecto de la isla:** `IslaPosicion=0` la integra en la barra; `1` la deja flotante con `IslaSeparacion` de 4 a 16. `IslaAnimaciones` ofrece apagadas, suaves o completas (0, 1 o 2). `IslaVidrio=1` añade degradado y, con `IslaBrillo`, reflejo y borde. Sin sombra, refracción ni desenfoque. A 125 %, `IslaVidrio=0` produjo capturas idénticas al acabado anterior.
- **Centro de Control:** `CentroEstilo=0` es Clásico; `1` es Cápsulas. `CentroOrden` y `CentroTamanos` guardan el editor; **Restaurar controles** devuelve la distribución inicial. `CentroVidrio=1` (por defecto) captura el fondo una vez al abrir: queda nítido entre las cápsulas y desenfocado dentro. El fondo capturado no se actualiza mientras el Centro está abierto. Con `CentroVidrio=0` se usa el fondo habitual sin captura. `CentroVidrioIntensidad` regula el material de 0 a 100 (65 por defecto). No hay opción `CentroDesenfoque`.
- **Ajustes e isla al 125 %:** comprobados el cambio de vista previa Clásico/Cápsulas, el indicador de almacenamiento y la cancelación de las dos confirmaciones sin borrar datos. En 60 ciclos, Ajustes subió 2,32 MiB Private y la isla 0,75 MiB, con GDI estable en ambos. Los fundidos de la isla con animaciones de Windows activadas quedan **NO VERIFICADOS**.
- **Mantenimiento:** `tools/medir.ps1 -Muestras 3 -IntervaloSeg 60` mide reposo. `tools/instalar.ps1 -Exe <ruta>` comprueba el SHA-256 en ejecución y conserva hasta tres respaldos.
- **Límites:** los ojos no siguen el cursor; las barras miden nivel de audio, no muestran un espectro. Sin notificaciones de Windows ni lectura directa de batería por BLE. Finder aún muestra crecimiento residual de recursos al abrir o buscar repetidamente.
- **Monitores:** Finder, Spotlight y Quick Look se abren en el monitor del cursor. Dock, barra e isla usan el principal. Varios monitores, DPI mixto, 150 %, pantalla completa exclusiva y Windows 10: **NO VERIFICADO**.
- **Batería de periféricos** se activa en General. BatteryHub lee en segundo plano al activar la opción, al abrir el Centro de Control, tras cambios de dispositivos de Windows y cada cinco minutos mientras esté activo. La isla puede avisar de una conexión o de batería baja (15 %). Probado con Baseus Bass BP1 Pro al 100 %; reconexión física automática, XInput sin mando y franja de la barra superior quedan pendientes.
- **Letras sincronizadas** envía el título y el artista a LRCLIB cuando se activa. **Almacenamiento → Limpiar registros y cachés** borra la caché local de letras y el registro anterior; conserva el registro actual.
- En 20 ciclos de la cápsula sola, la memoria privada tras apagar subió 1,23 MiB frente a 1,04 MiB en la prueba de control sin alternarla; los conteos GDI y USER no cambiaron. BatteryHub solo dio +1,64 MiB y +1 handle, sin periférico conectado.
- En reposo (isla y BatteryHub apagados, 3 tomas de 60 s con el mismo primer plano), la mediana de memoria privada fue 30,707 MiB en la instalada y 30,629 MiB en el candidato. Las medianas de handles fueron 535, 534 y 531 en ambos, pero el máximo de la primera toma fue 542 frente a 541; no se reemplazó la instalación.
- En el soak de 30 min del candidato (1920×1080, DPI 125 %, oscuro, `Isla=0`, `BatteryHub=0`), tras 5 min de calentamiento la memoria privada pasó de 34,043 a 34,090 MiB (+0,047 MiB) y las medianas de GDI, USER y handles quedaron en 63, 32 y 532. Es un dato observado: no explica el +2,22 MiB inicial.
- Tomas activas de 15 min (mismo entorno y primer plano, 5 min de calentamiento y 10 min medidos, solo ojos `IslaOjos=1`, sin parpadeo ni otros módulos): con `Isla=1`, `BatteryHub=0`, Private 33,953 MiB, pendiente +0,00645 MiB/min, WS 43,594 MiB y CPU 0,020 %; con `Isla=1`, `BatteryHub=1`, Private 34,539 MiB, pendiente +0,00462 MiB/min, WS 44,289 MiB y CPU 0,039 %. En ambas, 531 handles, 73 GDI, 36 USER y 8 hilos (medianas). Frente a 34,090 MiB con ambos apagados: −0,137 y +0,449 MiB, diferencias observadas, no aisladas del ruido.
- Ciclos de estabilidad en procesos de prueba: Finder, 20 por modo con 2.100 archivos en claro y oscuro, quedó en +0,28 a +0,94 MiB de memoria privada tras cerrar, con GDI estable. En la tanda de 40 cierres, el Centro de Control quedó en +0,95 MiB y 560 handles desde el ciclo 25. BatteryHub solo registró +1,62 MiB y +2 handles; con isla multimedia, +1,71 MiB y +5 handles, con GDI y USER estables. El control sin alternar opciones registró +2,16 MiB; estas diferencias no demuestran una fuga.
- **NO IMPLEMENTADO:** notificaciones y espectro (opcional). Windows permite listar notificaciones, pero rechaza la suscripción a eventos (`0x80070490`). Se descartó leerlas por sondeo por el temporizador permanente y la privacidad del contenido.
- **Acordeón del Centro de Control** (`c010a21`, `776b55c`, `e159bb4`): solo se abre una lista a la vez entre Wi-Fi, Bluetooth, salidas de audio y «Periféricos». Esta última solo aparece con BatteryHub activo y dispositivos visibles; muestra la batería y permite ocultar o renombrar desde el menú contextual. Tras 20 cierres del Centro: +0,328 MiB, sin aumento de GDI, USER ni handles. Tras 20 ciclos de BatteryHub: +1,281 MiB, sin aumento de esos contadores.
- **NO VERIFICADO:** Windows 10, DPI al 100 % y 150 %, multimonitor y pantalla completa exclusiva.

Menú del sistema (Inicio, Configuración, Suspender, Reiniciar, Apagar, Bloquear).
Nombre de la app activa (minimizar, maximizar, cerrar).
⌃ iconos de la bandeja (antivirus, VPN, Drive…), Wi-Fi, volumen, batería y fecha/hora. Cambia entre modo claro y oscuro desde el Centro de Control.
- **Centro de Control** (icono de dos interruptores en la barra): brillo, volumen, Wi-Fi, Bluetooth, No molestar, Compartir cercano y multimedia con carátula. El altavoz permite elegir la salida predeterminada; si Windows no admite el cambio, la lista queda en solo lectura y puedes abrir Ajustes de sonido. Wi-Fi busca redes al abrir la lista o pulsar «Volver a buscar redes». MacDock solicita la conexión solo si existe un perfil guardado; para redes nuevas abre Configuración de Windows, sin pedir contraseñas. Bluetooth separa los emparejados de los cercanos: la búsqueda solo detecta Bluetooth clásico, no BLE. El emparejamiento y la conexión se hacen en Configuración de Windows. Al cerrar la lista, se descartan los resultados pendientes; Windows puede tardar unos segundos en terminar la búsqueda Bluetooth ya iniciada.
Flyout de la bandeja (^) sin que aparezca la barra de Windows; se restaura el ocultamiento al cerrar.
🗂️ Finder
<img src="docs/img/finder.png" alt="Finder">
**Medición de Finder con 2.100 archivos:** misma carpeta y proceso de prueba WinForms nuevo por serie, escala de aplicación 1,25. Medianas de tres series en tema claro (antes de abrir / tras el primer cierre / tras 20 ciclos, memoria privada en MiB): `238e6f0` lista 19,43 / 37,76 / 41,04 e iconos 19,42 / 37,89 / 41,53; `0ee1159` lista 19,47 / 31,13 / 35,79 e iconos 19,34 / 30,75 / 35,51. El criterio de memoria al primer cierre es no superar al Finder anterior en más de 2 MiB. Columnas, galería, búsqueda avanzada y etiquetas no tenían equivalente en la base; en oscuro, el filtro por etiquetas pasó de 20 a 23 objetos USER y de 561 a 575 handles entre el primer cierre y el ciclo 20.

Explorador de archivos propio: barra lateral con favoritos, vista de iconos con miniaturas o de lista, ordenar por nombre/fecha/tipo/tamaño y buscador.
Copiar, cortar, pegar, renombrar, papelera, arrastrar y soltar, Quick Look y «Abrir terminal aquí».
Se actualiza solo cuando cambia la carpeta. Solo usa memoria mientras está abierto.
- Asigna colores desde el menú contextual de Finder. Ctrl+Mayús+T filtra por color. El índice `tags.txt` se guarda en `%LOCALAPPDATA%\MacDock`, sin modificar los archivos etiquetados.
- Ctrl+3 abre la vista de columnas. Selecciona una carpeta para explorar el siguiente nivel; Ctrl+1 y Ctrl+2 vuelven a iconos y lista.
- Ctrl+4 abre Galería. Selecciona un elemento para ver su miniatura o, si no está disponible, su icono.
- Ctrl+Mayús+F abre los filtros de búsqueda (nombre, tipo, fecha y ubicación). Enter busca en la carpeta actual y sus subcarpetas; los resultados se pueden cancelar.
🔍 Spotlight (Alt + Espacio)
<img src="docs/img/spotlight.png" alt="Spotlight">
Busca apps, archivos y carpetas (usa el índice que Windows ya tiene), ajustes de Windows y hace cálculos (25*4 → 100).
👀 Quick Look (Espacio)
Selecciona un archivo y presiona Espacio: vista previa grande de fotos, texto y código, y PDF/Word/Excel con los visores de Windows. Funciona en el Finder, en las pilas y en el Explorador de Windows.
🔴🟡🟢 Botones de ventana estilo Mac
Los botones de cerrar, minimizar y maximizar se muestran como los de Mac en todas las ventanas: a color en la ventana activa y en gris en las demás.
Es una capa encima de los botones de Windows: no modifica las apps.
🎨 Apariencia
Acento azul, cursor estilo Mac, fuente Inter (libre), letras suavizadas y sin sonidos del sistema.
Fondos aurora que cambian con la hora del día, también en la pantalla de bloqueo.
Carpetas azules, Explorador con iconos grandes, menú Inicio más limpio y escritorio limpio.
Esquinas activas: lleva el mouse a una esquina para ver todas las ventanas o el escritorio.
Clic derecho en el escritorio con estilo Mac, con todas las opciones de Windows.
<img src="docs/img/fondos.png" alt="Fondos dinámicos">
🔋 Batería y rendimiento
Ajuste	Qué hace
Pantalla a 60 Hz con batería	Automático: máxima frecuencia enchufado y 60 Hz con batería.
Sin Turbo con batería	Menos calor y bastante más autonomía.
App Nap	Las apps que no usas pasan a modo eficiencia (nunca las que suenan).
Pantalla y suspensión	Con batería: atenúa al minuto, apaga a los 3 y duerme a los 15.
Hibernar al cerrar la tapa	Con batería, no gasta nada mientras está cerrada.
Ahorro de energía al 40 %	Se activa antes (Windows trae 20–30 %).
Apps en segundo plano, Game Bar	Dejan de correr y de grabar escondidas.
Apagar Docker/WSL	Un clic en el dock libera la RAM y la batería de su máquina virtual.
Consumo

Mediciones en un equipo con Windows 11, 60 s en reposo, mediana de 3 repeticiones:

Configuración	CPU (por minuto)	Memoria privada
Animaciones apagadas	~0,14 s (~0,2 % de un núcleo)	~32 MB
Animaciones encendidas	~0,83 s (~1,4 % de un núcleo)	~36 MB
Finder y Quick Look usan memoria solo mientras están abiertos. Los ajustes de Windows no consumen nada (son configuración).
El mínimo de .NET Framework 4 + WinForms con un formulario vacío ronda los 21 MB, por lo que la cifra de MacDock parte de ese suelo y no es comparable con la de una app nativa.
Los valores varían según el equipo y lo que esté haciendo Windows en segundo plano.
Instalación
Descarga el zip y descomprímelo. Si no está, ejecuta build.ps1.
Doble clic en Instalar MacDock.exe y acepta.
Si aparece «Windows protegió su PC» o Defender lo bloquea, es porque el programa no tiene firma digital comercial y usa funciones que los antivirus miran con desconfianza (ocultar la barra de tareas, gestionar ventanas). Puedes enviar el archivo a Microsoft como falso positivo y revisar el código aquí.
Al terminar te pregunta si quieres abrir los Ajustes de Windows:
A: batería y velocidad recomendadas.
M: todo el aspecto Mac.
O elige por número solo lo que quieras.
Listo. El dock arranca solo cada vez que enciendes la PC.

Requisitos: Windows 10 u 11 de 64 bits. Nada más: .NET Framework 4 ya viene con Windows.

Desinstalar

Cualquiera de estas opciones deja Windows exactamente como estaba:

Doble clic en Desinstalar MacDock.exe.
Menú Inicio → Desinstalar MacDock.
Configuración → Aplicaciones → Aplicaciones instaladas → MacDock → Desinstalar.

¿Solo quieres deshacer los ajustes? Abre «Ajustes de Windows (batería y más)» y escribe R.

Atajos
Atajo	Acción
Alt + Espacio	Spotlight
Espacio	Quick Look del archivo seleccionado
Win + V	Historial del portapapeles (se activa en los ajustes)
Shift + clic derecho	Menú completo de Windows
Esquina superior	Ver todas las ventanas
Esquina inferior izquierda	Escritorio
Finder: Ctrl+1 / Ctrl+2	Vista de iconos / lista
Finder: Ctrl+Shift+.	Mostrar archivos ocultos
Configuración

Abre **Ajustes de MacDock** con clic derecho en el dock o desde el menú del logo en la barra superior. Los cambios se aplican sin reiniciar y se guardan en `%LOCALAPPDATA%\MacDock\config.ini`:

- **Almacenamiento** muestra el espacio del volumen y el tamaño de la Papelera. La limpieza borra el registro anterior y la caché de letras.
- Busca opciones de cualquier sección con **Ctrl+F**. Pulsa **Esc** para limpiar la búsqueda o cerrar Ajustes si ya está vacía.
- En **Apariencia** puedes activar o apagar el **indicador de volumen**. Por defecto aparece sobre el dock con 16 segmentos durante 1,5 s; también puedes elegir barra continua, centrarlo y cambiar su duración. Si Windows no permite registrar las teclas, conserva su propio indicador.
- Si las opciones no caben, usa la rueda o arrastra la barra fina del panel.
- Los selectores de Ajustes se abren dentro de la ventana. Usa las flechas para elegir y Enter para aplicar.

Clave	Qué controla
VistaPrevia	Vista previa de ventanas (por defecto 1)
AnimVentanas	Interruptor general de animaciones
AnimAbrirScale / AnimMinGenie / AnimCerrarScale	Apertura, Genie y cierre
AnimGenieVel	Velocidad del Genie: 0 / 1 / 2
MenuBarAutoHide	Ocultar la barra superior
IconSize, Magnify, Magnification	Tamaño y lupa del dock
AutoHide, HideTaskbar	Autoocultar el dock y la barra de Windows
AutoTheme, Clock12h, Diagnostico	Tema automático, reloj y registro de diagnóstico
Preguntas frecuentes

¿Es seguro? Sí. No se inyecta en otras apps, no modifica archivos de Windows y no necesita administrador. La única excepción es el ajuste opcional de carpetas azules, que pide permiso una vez porque el icono de carpeta es de todo el sistema. Antes de cambiar algo guarda un respaldo, y el desinstalador lo restaura.

¿Por qué no se cambian los menús o botones dentro de cada app? Eso solo se logra inyectando código en cada programa, y es lo que vuelve inestable a Windows y hace saltar a los antivirus. MacDock prefiere capas por encima y configuración oficial de Windows.

¿Funciona en varias pantallas? El dock y la barra superior van en la pantalla principal. El comportamiento con varios monitores o DPI distintos no está verificado.

No veo la vista previa. Solo aparece sobre apps en ejecución, con el dock visible y sin menús abiertos. Comprueba que VistaPrevia no esté en 0 y que estés usando la versión instalada más reciente.

Las animaciones no se ven. Están apagadas por defecto: actívalas en el menú Animaciones de ventanas.

Al pulsar Suspender, el equipo se apaga o hiberna. MacDock llama a SetSuspendState(Suspend, false, false) y no cambia la configuración de energía. Prueba la suspensión nativa de Windows y revisa powercfg /a: depende de la configuración de energía y del firmware de tu equipo.

Al encender, tarda unos segundos en aparecer el estilo. Es normal: Windows arranca los programas de inicio unos segundos después de mostrar el escritorio.

Algo no se ve bien. Clic derecho en el dock → Ajustes de MacDock: desactiva el ajuste correspondiente. Si algo falla, la barra de Windows vuelve sola.

Compilar desde el código

No necesitas Visual Studio:

.\build.ps1

El resultado queda en build\ y en Releases\MacDock-Instalador.zip.

Archivo	Qué es
src/Dock.cs	El dock, las pilas, soltar archivos, los atajos, las opciones y la configuración
src/DockPreview.cs	La vista previa de ventanas (miniaturas DWM)
src/WindowAnimations.cs	Animaciones de apertura, Genie y cierre
src/WinWatch.cs	Seguimiento de ventanas
src/MenuBar.cs	La barra superior y su ocultación automática
src/Finder.cs	El explorador de archivos
src/Spotlight.cs	El buscador (Alt + Espacio)
src/QuickLook.cs	La vista rápida (Espacio)
src/Stack.cs	Las pilas del Escritorio y Descargas
src/ShellMenu.cs	El menú del escritorio con las opciones reales de Windows
src/PowerActions.cs	Suspender, reiniciar, apagar y bloquear
src/Saver.cs	App Nap y esquinas activas
src/Setup.cs	El instalador y desinstalador
src/ajustes.ps1	El menú de ajustes de Windows
src/cursor-mac.ps1	El generador del cursor
Créditos y licencia
Basado en Cristhianmcc/macdock. Código: MIT — ver LICENSE.
Fuente Inter © The Inter Project Authors, licencia SIL Open Font License 1.1 (src/fonts/OFL.txt).
Si te sirvió, deja una ⭐ y compártelo.
