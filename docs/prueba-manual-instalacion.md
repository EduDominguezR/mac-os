# Prueba manual de instalación

La instalación real se hace en una VM Windows 11 con punto de control, no en el PC de trabajo. No se verificó ninguna VM apta en este entorno.

## Preparación

1. Guarda un punto de control inicial. Para el candidato actual, verifica el ZIP y los dos ejecutables contra la [tabla de hashes de L2c](validacion-final.md#l2c-transiciones-entradas-y-paquete). Este paquete conserva la versión `3.7.0.0`; distingue los candidatos por hash, no por el campo de versión.
2. Escanea los archivos con Defender. Si hay una detección, detén la prueba y conserva el nombre, la hora y la ruta del evento. Anota un aviso de SmartScreen por separado de un error de MacDock.
3. Antes de tocar nada, registra los procesos `MacDock`, los accesos del menú Inicio y los valores de inicio automático y desinstalación que pertenecen a MacDock.

## Instalación limpia, actualización y desinstalación

| Paso | Comprobaciones | Estado |
|---|---|---|
| Instalar en limpio | Abrir el instalador y revisar un único proceso, un único acceso por acción, la versión indicada y la ruta de inicio automático. Abrir y cerrar MacDock una vez. | PENDIENTE |
| Entradas de MacDock | Verificar que el icono del Dock y el botón de la barra superior estén apagados de inicio, y que funcionen al habilitarlos. Comprobar el atajo configurable. Win, Ctrl+Esc y el botón Inicio de Windows no están redirigidos en este paquete. | PENDIENTE |
| Preparar actualización | Instalar la versión anterior en otro punto de control. Usar datos desechables: tema, orden de iconos, favoritos y, si existe, anclados del lanzador. Guardar copias de `config.ini`, `order.txt`, favoritos y `lanzador-anclados.txt`, cuando existan. | PENDIENTE |
| Actualizar | Instalar el candidato encima. Comparar los archivos anteriores por contenido y comportamiento, revisar accesos y comprobar que no hay procesos duplicados. No asumir que un cambio de formato es pérdida de datos: comprobar también el orden mostrado. | PENDIENTE |
| Desinstalar | Confirmar que desaparecen solo registro, inicio y accesos de MacDock. Comprobar qué datos quedan y que los ajustes respaldados vuelven a sus valores previos. Anotar errores y respaldos conservados. | PENDIENTE |
| Restaurar tras un fallo | En un punto de control desechable, reproducir un fallo de restauración sin usar datos del usuario. Verificar que MacDock informa del fallo y conserva el respaldo. Volver al punto de control. | PENDIENTE |

La prueba en seco de `tools/DryRun.cs` usa un registro y un backend de energía simulados. Verificó la limpieza de accesos y scripts de prueba, la restauración de respaldos, `config.ini` y la conservación ante un fallo simulado. No comprobó el registro real de inicio automático o desinstalación ni la ejecución del instalador.

L2c repitió la auditoría estática del ZIP y el escaneo de Defender, sin ejecutar el instalador ni el desinstalador. Instalación, actualización, desinstalación y SmartScreen siguen pendientes de VM.
