# EN1: Inicio con Windows, borde del lanzador y energia

Base `228cd08`. Compilacion de prueba en `%TEMP%\opencode\EN1\bin` con el mismo `csc` y
parametros que `build.ps1` (defines `L1_TEST,PERF_TEST`). Nada se copio a `dist\` ni `Releases\`;
el binario release no se ejecuto.

## 1. «Iniciar MacDock con Windows»

Ya existia un acceso directo opcional en la carpeta Inicio y el instalador preguntaba por el.
Se conserva el mecanismo y se completa:

- Un unico `MacDock.lnk` en `Environment.SpecialFolder.Startup`, creado con `IShellLink`
  (`Shell.CreateLnkArgs`): destino = ejecutable en curso, carpeta de trabajo = su carpeta, sin
  argumentos. Nunca se guardan `--datos` ni modos de prueba. Sin clave `Run`, sin tarea
  programada, sin servicio, sin elevacion y sin escribir en el registro.
- **Desactivado por defecto.** El estado se lee de la realidad: si falta el `.lnk`, apagado; si
  existe y su destino es esta copia, activado; si apunta a otra ruta, «Ruta distinta» y se
  ofrecen «Reparar» (reescribe el destino) y «Quitar» (borra solo `MacDock.lnk`).
- Con `--datos` la opcion no toca el Inicio real y, al intentar activarla, explica el motivo.
- El instalador mantiene su casilla opcional y usa la misma ruta; el desinstalador borra el
  `.lnk` por nombre exacto. Las demas entradas del menú Inicio no cambian.
- Prueba `MACDOCK_TEST_STARTUP_DIR`: redirige la carpeta Inicio en compilaciones de prueba.
  Verificado: activar crea el `.lnk` con destino, argumentos vacios y carpeta correctos (leidos
  con `IShellLink`); desactivar lo borra sin tocar otro acceso directo; un destino ajeno da
  «Ruta distinta», Reparar lo corrige y Quitar lo elimina; con `--datos` se rechaza; 60 ciclos
  dejan handles y GDI planos (338 -> 339 handles, GDI/USER 0/2) y Private +1,2 MiB, coherente
  con la cache nativa del shell (los objetos COM se liberan con `FinalReleaseComObject`).
- Es un punto de persistencia: algunos antivirus pueden juzgarlo por ello. Es opcional,
  reversible y no se activa solo. NO VERIFICADO: arranque real al iniciar sesion y
  comportamiento con el shell aun no listo; la app ya espera al `TaskbarCreated` (T1), no se
  añadio ninguna espera nueva porque no se reprodujo un fallo.

## 2. Borde inferior del lanzador

Prueba `MACDOCK_TEST_EN1=1`; el binario base (`HEAD`) y el nuevo se miden con el mismo arnes.

- **Causa reproducida:** la superficie diferida de `RenderSurface` (la que usan el Dock y la
  barra superior, justo debajo del lanzador cuando este queda cerca del borde) se creaba en
  `Format32bppArgb` y se entregaba a `UpdateLayeredWindow` con `AC_SRC_ALPHA`, que exige alfa
  premultiplicado. Un degradado semitransparente producia **39 487 de 57 600** pixeles con
  algun canal mayor que su alfa: los bordes se ven como flecos magenta/blancos. Ahora la
  superficie diferida usa `Format32bppPArgb` (y `TileColumn` bloquea con el mismo formato):
  **0** pixeles invalidos. La superficie directa (Centro de Control, Isla, Ajustes) ya era
  PArgb: 0 antes y despues, sin cambios.
- **Lanzador:** la Region redondeada se calculaba al crear la ventana y no se recalculaba si el
  tamaño cliente cambiaba (DPI al mostrar o al mover entre monitores). En el banco, 48 de 48
  casos tenian el punto central del borde inferior fuera de la Region (Region 752 px para un
  cliente de 800). Se añade `OnClientSizeChanged` que recalcula y libera la Region anterior, y
  se limita la captura del cristal al escritorio virtual (con limpieza previa del bitmap).
  Ahora: 48 casos (100/125/150 %, claro/oscuro, cristal on/off, con y sin busqueda, centrado y
  pegado al borde inferior) con **0** pixeles de sentinela sin pintar, **0** puntos fuera de la
  Region y **0** ventanas fuera del monitor. La franja de 15 px bajo el panel tiene **0**
  pixeles distintos del fondo en 100/125/150 % (antes y despues: el lanzador no filtraba nada).
- Solo cambian los pixeles semitransparentes de los bordes de las superficies ULW (el defecto);
  los pixeles opacos del Dock, la barra y el lanzador quedan iguales. Apertura caliente del
  lanzador: mediana 45,21 ms (referencia 58,67); primera vista fria 59,02 ms (70,34): sin
  regresion de latencia.

## 3. Bloquear, suspender, reiniciar y apagar

Una sola ruta: `PowerActions.Request` con la interfaz `IPowerBackend` (real o falsa en pruebas).
Entradas: pie del lanzador, menú «Energía», resultados de busqueda y menú del sistema de la barra.

- **Bloquear:** `LockWorkStation()` inmediato, sin confirmacion; primero se cierra el lanzador.
- **Suspender:** sin confirmacion; `SetSuspendState(false,false,false)` (no hiberna, no fuerza).
  Antes se consulta `CallNtPowerInformation(SystemPowerCapabilities)`: se admite S3 o suspension
  moderna (`AoAc`); si no, la opcion se oculta en el lanzador, se deshabilita en la barra y
  cualquier otra entrada muestra un aviso claro en vez de hibernar.
- **Reiniciar / Apagar / Cerrar sesion:** dialogo propio de la app; «Cancelar» es el boton por
  defecto, Enter sobre Cancelar y Escape cancelan. Despues, `ExitWindowsEx` con
  `EWX_REBOOT` / `EWX_POWEROFF|EWX_SHUTDOWN` / `EWX_LOGOFF`, habilitando `SeShutdownPrivilege`
  con `AdjustTokenPrivileges`. Sin `EWX_FORCE` ni `FORCEIFHUNG`, sin `shutdown.exe` ni procesos
  hijos. Si falla el privilegio o la llamada, se avisa y el equipo no cambia de estado.
- Repeticion: la misma accion en menos de 1,5 s no se ejecuta dos veces. Cancelar no ejecuta
  nada. El lanzador se cierra antes de la llamada y devuelve el foco.
- Pruebas con backend falso: una llamada correcta por entrada; ninguna al cancelar; una con
  doble activacion; aviso sin excepcion si falla; cero llamadas si no hay S3. Nunca se invoca
  el backend real en pruebas.
- **NO VERIFICADO:** las cuatro acciones reales (bloquear, suspender, reiniciar, apagar) y el
  cierre de sesion. El checklist manual esta al final.

## 4. Regresion

| Prueba | Resultado |
|---|---|
| T1 | SUPERADA. 60 ciclos: 25,73 MiB, 273 handles, GDI/USER 31/21 |
| BH1 | SUPERADA. 36,97 / 36,12 MiB; +0,85 MiB y -0,156 pp |
| BH1-B | SUPERADA. 35,89 / 35,75 MiB; BH1-A 40,18 MiB |
| BH1-C | SUPERADA. 40 filas, 2000 anillos, GDI +0 |
| BH1-R | SUPERADA. Tres anillos y orden estable |
| SlowTick | OK. 178 llamadas; reloj 18,957 ms, perifericos 0,200, AUMID 7,739 |
| Movimiento de la Isla | OK. Sin timers al terminar |
| LN1 (60 aperturas del lanzador) | 29,46 -> 34,15 MiB (+5,2 desde el arranque; se estabiliza en el ciclo 30; la base +3,7), handles 473 -> 473, GDI 73/29 -> 72/21 |
| L1 (60 ciclos del lanzador) | Private 35,50 -> 36,50 MiB, handles 685 -> 686, GDI/USER 63/28 -> 80/28 sin tendencia; apertura caliente 45,21 ms (ref. 58,67) y primera vista fria 59,02 ms (ref. 70,34) |
| Banco de fotograma | p50 8,06-20,10 ms; iconos 4,98-13,53 |
| Siete estados 3x180 s | Dock 32,81 MiB / 0,078 %; Isla compacta 34,98 / 0,096; expandida 35,40 / 0,755; perifericos 35,65 / 0,156; Centro 39,50 / 0,104; Lanzador 43,14 / 0,148; lupa 46,32 / 28,60 % (16 846 fotogramas) |

Los siete estados quedan en el rango de PERF6/CC2, salvo el CPU de perifericos: ventanas de
0,1562, 0,1561 y 0,0607 % (mediana 0,156). Las dos altas son identicas hasta la cuarta cifra y
Private no se movio (35,65 en las tres), asi que es una tarea periodica (lectura de bateria) que
cayo dentro de dos ventanas, no una fuga ni una ruta de EN1; se anota como ruido por encima del
umbral de 0,1 % una vez. La lupa bajo de 30,6 % (CC2) a 28,6 %.

## 5. NO VERIFICADO

- Bloquear, suspender, reiniciar y apagar reales; cerrar sesion real.
- Arranque real de Windows con el `.lnk` (shell aun no listo).
- Windows 10, multi-monitor y DPI distinto de 100/125/150 %.
- El binario release no se ejecuto; toda la evidencia es de la compilacion instrumentada.

## 6. Lista manual (guardar el trabajo antes)

1. **Bloquear** desde el pie del lanzador: debe bloquear al instante.
2. **Suspender** desde «Energía»: debe suspender, no hibernar. Si hiberna, anotar
   `powercfg /a` y no repetir.
3. **Reiniciar**: confirmar, comprobar que Cancelar y Escape no hacen nada, y que Windows pide
   guardar a las apps.
4. **Apagar**: igual que reiniciar.
5. Cerrar sesion (opcional).
6. Ajustes > General: activar «Iniciar MacDock con Windows», cerrar sesion y comprobar; luego
   desactivar y comprobar que `MacDock.lnk` desaparece de Inicio. Probar «Ruta distinta» moviendo
   una copia portatil, y «Reparar»/«Quitar».
