# PERF3-D: motor de movimiento de la Isla

Fecha: 2026-12-11. Base: `b48c320`. Alcance: solo el movimiento de la Isla. No toca PERF3-B, BH1-C, la validacion global ni el RC.

## Que habia

El motor usaba tres `Forms.Timer` (`motion`, `panelFadeMotion`, `equalizer`) y ya cerraba todos al terminar. Los problemas eran de ritmo y de continuidad visual:

- El cambio de panel duraba 160 ms con `EaseOut` y el timer corria a 24 ms (unas 42 lecturas por segundo, 7 fotogramas en total): se percibia a saltos.
- `SwitchPanel` solo pasaba direccion en el modo "Completas"; el modo por defecto "Suaves" llamaba a `BeginPanelFade(0)`, que es un fundido del fotograma congelado. El panel entrante se dibujaba ya quieto debajo del viejo, sin desplazamiento.
- La caratula nueva entraba con un fundido de la version reducida (64 px escalada al 92,5 %) y, al llegar a 1, se dibujaba la nitida de golpe: salto visible.
- El resorte de la forma integraba siempre 4 subpasos con `dt = min(0.032, transcurrido)/4`, asi que un tick tardio se perdia: la animacion se alargaba en lugar de recuperar el tiempo real.
- `TickPanel` redibujaba el panel Sistema cada segundo aunque los valores no cambiaran.

## Que se cambio

| Archivo | Cambio |
|---|---|
| `src/Island.cs` | Cambio de panel a 240 ms con `EaseInOut` y timer a 16 ms; direccion tambien en "Suaves"; escala sutil del contenido en el cruce no direccional; caratula con dos superficies precalculadas (64 px suave y 96 px nitida) y cruce real; resorte con subpasos de 8 ms sobre el tiempo real; compresion de 4 px al pulsar botones; `TickPanel` no redibuja si los valores del panel Sistema no cambian. |
| `src/Ui.cs` | Gancho `Ui.AnimationOverride` solo bajo `#if PERF_TEST` para que el banco pueda animar en un equipo con las animaciones de Windows apagadas. No entra en la compilacion normal. |
| `tools/DryRun.cs` | Rutina `CheckMotion` y modo `--motion` (variable `MACDOCK_TEST_ISLA_MOTION=1`) para medir fotogramas, ciclos y capturar intermedios. |

### Duraciones y curvas finales

| Transicion | Duracion | Curva | Timer |
|---|---|---|---|
| Hover / pressed de botones | 1 fotograma | color y desplazamiento de 2 px | sin timer |
| Compresion al pulsar | mientras dura el clic | 4 px de recorte | sin timer |
| Cambio de panel | 240 ms | `EaseInOut` (coseno) | `panelFadeMotion`, 16 ms |
| Cambio de caratula | 200 ms | `EaseInOut` | `panelFadeMotion`, 16 ms |
| Texto de la caratula | 200 ms, 5 px | `EaseOut` | `panelFadeMotion`, 16 ms |
| Expansion / contraccion | resorte hasta reposar, sin duracion fija | resorte rigidez 520, amortiguacion 31 (29 al caer) | `motion`, 16 ms |
| Navegacion entre paneles encolada | arranca al terminar la actual | - | reutiliza `panelFadeMotion` |

El resorte integra pasos de 8 ms sobre el tiempo transcurrido real, con un minimo de 1 y un maximo de 8 pasos (64 ms): si un tick llega tarde, la forma recupera el retraso en lugar de estirar la animacion.

## Comportamiento por caso

- **Animaciones apagadas** (`style.Animations = 0` o `Ui.ClientAreaAnimation` en falso): `Animate` es falso, `BeginPanelFade` y `StartMotion` salen sin armar timer y `UpdateExpansion` llama a `SnapShape` + `ShowFrame`. Estado final inmediato, sin superficies temporales ni timers.
- **Cambio de panel a mitad de otro**: se encola en `queuedPanel` y arranca al terminar; no se pierde ni se solapa.
- **Caratula durante un cambio de panel**: `BeginMediaEffect` reutiliza el timer ya armado; el cruce de caratula no pisa el desplazamiento direccional.
- **Arrastre**: `BeginPanelFade` sale sin animar mientras `dragging` o `draggingVolume`.
- **Ocultar animando**: `AdvancePanelFade` comprueba `Visible`/`expanded` y suelta el timer y la superficie.
- **Panel Sistema**: si CPU, RAM y bateria no cambiaron, no se redibuja.

## Medicion

Mismo arnes en las dos compilaciones, para que la comparacion sea valida:

- `i0`: arbol de `b48c320` (Island y Ui originales) + `tools/DryRun.cs` nuevo.
- `i1`: arbol de trabajo.
- Compiladas en `%TEMP%\opencode\PERF3\bin\i0` e `i1` con `%TEMP%\opencode\PERF3\build-perf.ps1`.
- Ejecucion: `MacDock.exe --datos <carpeta aislada> --l1-test <salida>` con `MACDOCK_TEST_ISLA_MOTION=1`. Cada fotograma se pide a mano (`AdvanceShape` / `AdvancePanelFade`) para medirlo aislado, sin bombear mensajes. 5 series por transicion, se informa la mediana de p50, p95 y el maximo. Una pasada de calentamiento previa.

Milisegundos por fotograma, corrida final:

| Transicion | i0 p50 / p95 / max | i1 p50 / p95 / max |
|---|---|---|
| Expansion | 0,94 / 3,59 / 4,51 | 0,96 / 3,71 / 4,26 |
| Contraccion | 0,58 / 2,75 / 2,99 | 0,55 / 1,60 / 2,72 |
| Panel derecha | 1,38 / 2,70 / 3,08 | 1,31 / 2,77 / 2,84 |
| Panel izquierda | 1,24 / 2,80 / 3,02 | 0,98 / 2,74 / 2,83 |
| Caratula | 1,61 / 3,45 / 4,24 | 1,74 / 3,43 / 4,95 |

Repeticion de la misma medida (mismo arnes, otra sesion):

| Transicion | i0 p50 / p95 / max | i1 p50 / p95 / max |
|---|---|---|
| Expansion | 0,65 / 2,42 / 3,90 | 0,81 / 3,61 / 3,66 |
| Contraccion | 0,44 / 1,76 / 2,03 | 0,60 / 1,62 / 2,80 |
| Panel derecha | 1,07 / 1,85 / 2,62 | 1,02 / 1,47 / 2,99 |
| Panel izquierda | 1,22 / 2,04 / 3,12 | 1,17 / 2,38 / 2,90 |
| Caratula | 1,33 / 2,91 / 3,20 | 1,60 / 3,76 / 4,00 |

Lectura: el coste por fotograma queda igual dentro del ruido (+-0,3 ms entre sesiones), salvo la caratula, que sube unos 0,2 ms de p50 porque ahora mezcla dos superficies. La ganancia no es de milisegundos por fotograma sino de cadencia: 160 ms a 24 ms dan unos 7 fotogramas; 240 ms a 16 ms dan unos 15. La cuenta de fotogramas del arnes no refleja esa cadencia porque pide cada fotograma a mano con `Sleep(16)`, que en este equipo rinde unos 26 ms por vuelta (6-7 fotogramas por cambio en i0 y 8-9 en i1); sirve para el coste por fotograma, no para los fotogramas reales.

### Ciclos, memoria, CPU y handles

60 ciclos de cada tipo, muestreo cada 10, con el bucle de mensajes real. Corrida final:

| Ciclo | Private inicial -> final (MiB) | Tramo 30-60 | Handles | GDI/USER | CPU |
|---|---|---|---|---|---|
| i0 expandir/contraer 60 | 25,64 -> 28,24 | +0,26 | 337 -> 339 | 25/18 -> 25/18 | 5,05 % de un nucleo (3484 de 69013 ms) |
| i1 expandir/contraer 60 | 25,59 -> 28,13 | +0,32 | 337 -> 339 | 25/18 -> 25/18 | 3,73 % (2500 de 67103 ms) |
| i0 cambio de panel 60 | 28,24 -> 28,30 | 0,00 | 340 -> 346 | 25/18 -> 25/18 | 7,77 % (922 de 11859 ms) |
| i1 cambio de panel 60 | 28,13 -> 28,44 | 0,00 | 340 -> 355 | 25/19 -> 25/19 | 8,05 % (1328 de 16496 ms) |
| i0 cambio de caratula 60 | 28,30 -> 28,58 | +0,25 | 347 -> 338 | 25/18 -> 25/18 | 6,10 % (750 de 12301 ms) |
| i1 cambio de caratula 60 | 28,44 -> 28,73 | +0,02 | 356 -> 348 | 25/19 -> 25/19 | 8,50 % (1172 de 13783 ms) |

- No hay crecimiento lineal: la memoria sube en el calentamiento (fuentes y superficies de GDI+) y se aplana en el tramo 30-60 (+0,32 MiB como maximo, y en dos bloques 0,00). Los handles oscilan y bajan al final.
- CPU por transicion: panel 15,4 -> 22,1 ms; caratula 12,5 -> 19,5 ms. Es lo esperado: la transicion dura 240 ms en vez de 160 y 200 en vez de 160, con el mismo coste por fotograma, asi que consume mas CPU por animacion y menos por fotograma. El porcentaje mientras anima es el mismo (7,8 % frente a 8,1 %).
- Timers activos al terminar: ninguno, en las dos compilaciones. `panelFade` y `animatedCover` quedan a nulo.

## Revision visual

Fotogramas intermedios volcados desde `expandedFrame`:

- `%TEMP%\opencode\PERF3\cap-final\panel-00.png` a `panel-07.png`: el panel viejo sale por la izquierda recortado y el nuevo entra desde la derecha; el encabezado ("Hoy") y las flechas no se mueven.
- `%TEMP%\opencode\PERF3\cap-final\caratula-00.png` a `caratula-07.png`: la caratula entra al 92,5 % con la version suave y se asienta en la nitida, sin salto al final.

Energia de borde dentro de la caratula (sube al enfocar), medida sobre los fotogramas:

- Antes: 0,85 -> 2,37 en 6 fotogramas, subiendo desde casi nada (el fotograma congelado se fundia encima).
- Ahora: 2,81 -> 2,37 en 7 fotogramas, arranca ya dibujada y se asienta.

## Limites conocidos

- `panelFade` sigue siendo un fotograma congelado del panel saliente. Con el desplazamiento direccional se lee como contenido que se va; un panel saliente vivo exigiria dibujar dos veces por fotograma.
- El cruce de caratula usa una copia de 64 px como "desenfoque": es submuestreo, no un desenfoque gaussiano. Da el mismo efecto y no cuesta nada por fotograma.
- En el cruce no direccional el contenido se escala un 1,5 % y el fotograma congelado no, asi que puede quedar un fantasma de 1-2 px en el borde durante 240 ms.
- 16 ms es lo mas cerca de 60 Hz que permite `Forms.Timer`; su granularidad real es de 15,6 ms.

Revisado el 2026-12-12 con la compilacion `4600350` y el mismo banco: expansion p95 1,99,
contraccion 1,02, panel 1,50-1,66 y caratula 2,02 ms. Los cuatro limites siguen y ninguno se toca:
no hay una version mas barata que conserve el fotograma (ver `docs/PERF3.md`, deuda de PERF3-A/D).

## No verificado

- La interaccion real con raton a escala 1,0 en el escritorio del usuario (hover, clic, arrastre a mitad de transicion). El arnes ejercita los mismos metodos, no el bombeo de entrada real.
- Interrupciones poco frecuentes: nueva info multimedia a mitad de expansion, arrastre durante un cambio de panel. La guarda esta en el codigo, no se ha ejercitado.
- Equipo con las animaciones de Windows apagadas de verdad: se simula con `Ui.AnimationOverride = false`, que es la misma rama.
