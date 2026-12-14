# Presupuesto de RAM (R1)

Medido el 2026-12-07 sobre la compilación de `T` (`4f784c9`, SHA-256 `87D57FE4…3E8C03`),
en `%TEMP%`, con `--datos` temporal, un solo MacDock a la vez y `tools/medir.ps1`:
reposo tras 60 s de calentamiento y mediana de 3 muestras cada 60 s (máximo 2 repeticiones).
Private es la métrica principal; Working Set solo informativo. Ruido aceptado: ±1–1,5 MiB.
Pantalla 1536×864. Ningún dato personal.

Referencia: WinForms vacía compilada en `%TEMP%` (SHA-256 `9CBAFBB3…95C5F8`):
**21,20 MiB** Private, 24,03 MiB WS, 274 handles, 4 hilos, 0 % CPU.

Repetición de control: base por defecto medida dos veces, 33,05 y 33,48 MiB (Δ 0,43,
dentro del ruido).

## Base por defecto

| Métrica | Valor |
|---|---|
| Private | 33,05 MiB |
| Working Set | 39,35 MiB |
| Handles | 538 |
| GDI / USER | 63 / 34 |
| Hilos | 11 |
| CPU en reposo | 0,046 % |

Coste del dock sobre la referencia vacía: ~11,85 MiB Private y 264 handles.

## Coste por función (ordenado)

Δ = base con la función encendida − misma base con la función apagada. Un valor
negativo o menor de 1,5 MiB está dentro del ruido y se marca 0.

| # | Función (interruptor) | Δ Private | Δ handles | Estado |
|---|---|---|---|---|
| 1 | Letras de la isla (`IslaLetras`) | **+3,60 MiB** | +75 | por encima del ruido |
| 2 | Clima de la isla (`IslaClima`) | **+1,71 MiB** | +155 | por encima del ruido |
| 3 | Barra superior (`MenuBar`) | **+1,68 MiB** | +45 | por encima del ruido |
| 4 | Vista previa del dock (`VistaPrevia`) | +0,41 MiB | +3 | ruido |
| 5 | Lupa (`Magnify`) | +0,41 MiB | +3 | ruido |
| 6 | Finder (`UseFinder`) | +0,32 MiB | +4 | ruido |
| 7 | Animaciones de ventanas (`AnimVentanas`) | +0,14 MiB | +3 | ruido; apagado por defecto |
| 8 | BatteryHub (`BatteryHub`) | 0 (−0,75 MiB) | +11 | ruido |
| 9 | Spotlight (`Spotlight`) | 0 (−0,02 MiB) | +4 | ruido |

Paquete completo de la isla (Isla + letras + clima + BatteryHub, apagado por defecto):
**+5,56 MiB y +219 handles** frente a la base. La suma de sus partes (3,60 + 1,71 + 0)
cuadra con el total dentro del ruido.

| Base usada para las ablaciones de la isla | Private | Handles |
|---|---|---|
| `B-isla-todo` (todo encendido, ciudad Madrid) | 38,60 MiB | 759 |
| `B-sin-isla` | 33,04 MiB | 540 |
| `B-sin-letras` | 35,00 MiB | 684 |
| `B-sin-clima` | 36,89 MiB | 604 |
| `B-sin-batteryhub` | 39,35 MiB | 748 |

CPU en reposo de todas las configuraciones: 0,029–0,081 %, por debajo del 0,1 %
que exige el protocolo. No se observó crecimiento lineal en ninguna muestra.

Funciones sin interruptor de configuración, no medidas por separado: **Pilas/Stack**
y **Centro de Control**. Quedan dentro de la base.

## Efecto del snapshot de A1

| Condición | Private | Handles | Validez |
|---|---|---|---|
| Sin primer plano (escritorio sin ventana activa) | 32,67 MiB | 541 | dato aislado |
| Notepad maximizado 1536×864 | 34,57 MiB | 537 | **NO VERIFICADO** |
| Notepad 680×460 | 34,76 MiB | 535 | **NO VERIFICADO** |

Durante los tres tramos el escritorio no exponía ventana en primer plano (clase y
título vacíos en las tres comprobaciones), así que no se puede afirmar qué ventana
se capturó. La diferencia maximizada/pequeña (0,19 MiB) es ruido. **Efecto del
snapshot de A1: NO VERIFICADO**; repetir con la sesión desbloqueada y comprobar la
ventana en primer plano antes de muestrear.

## NGEN

No se aplicó. Una estimación cualitativa (menos código JIT y arranque algo más
rápido) no se puede cuantificar aquí: `ngen install` exige elevación y el protocolo
prohíbe elevar de verdad. **NO VERIFICADO.**

## Candidatos de optimización (no implementados)

1. **Letras de la isla** (+3,60 MiB, +75 handles): cargar solo con la isla abierta
   y liberar los recursos web/COM al cerrarla.
2. **Clima de la isla** (+1,71 MiB, +155 handles): consultar solo al abrir, cachear
   y liberar el cliente HTTP entre consultas.
3. **Barra superior** (+1,68 MiB, +45 handles): crear bandeja y temporizadores bajo
   demanda y soltar las cachés al ocultarla.
