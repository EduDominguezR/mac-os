# ARCH-ISLAND-01: límites de integración

La Fase 2 no crea una ventana, una opción de configuración ni un servicio para Dynamic Island. Tampoco implementa widgets, centro de notificaciones ni adaptadores de batería.

- `DockForm` ya decide cuándo hay una aplicación a pantalla completa (`fullApp`). Una futura vista debe usar esa decisión, sin instalar otro hook ni cambiar ventanas ajenas.
- `ControlCenter` controla su propio ciclo de vida y no depende de una futura vista. El trabajo de sistema debe quedar fuera del hilo de interfaz. Cualquier lectura en curso debe cancelarse al cerrar su vista; no debe crear un temporizador ni un hilo permanente.
- BatteryHub queda fuera de esta integración. No se encontró en el árbol ni en el historial disponible, por lo que no se conoce su contrato y no es posible verificar su preservación funcional. No se crea un sustituto ni se añade `--battery-probe`.

Antes de implementar una vista futura, hay que identificar el origen y el ciclo de vida de los datos y medir MacDock en reposo con la misma metodología de la Fase 2. Este documento no introduce código ejecutable.
