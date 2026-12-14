# Medir el reposo de MacDock en Windows

1. Usa el `MacDock.exe` x64 de compilación normal y comprueba su SHA-256. Antes de abrirlo, ejecuta `Start-MpScan -ScanType CustomScan -ScanPath <ruta-del-exe>` y espera a que Defender termine. Si detecta una amenaza, detén la prueba y guarda nombre, hora y ruta de la detección.
2. Verifica en Administrador de tareas que no haya otro `MacDock.exe`. Abre el candidato con `--datos` y una carpeta temporal absoluta. No abras el instalador, Ajustes ni el lanzador.
3. En Administrador de tareas → Detalles, registra el PID y habilita las columnas **Memoria (conjunto de trabajo privado)**, **Tamaño de confirmación**, **Identificadores**, **Objetos GDI** y **Objetos de usuario**. Los contadores de memoria del Administrador de tareas sirven de referencia visual; para comparar *Private MiB* usa `tools/medir.ps1`.
4. Desde PowerShell, ejecuta `.\tools\medir.ps1 -Proceso MacDock -Muestras 3 -IntervaloSeg 60`. Durante los tres minutos deja el mismo primer plano, sin mover el ratón ni abrir ventanas. Si usas Administrador de tareas para observar, déjalo fijo desde antes de iniciar la toma y coloca el puntero lejos de MacDock.
5. Conserva la mediana de Private, CPU, handles, GDI y USER. Si el primer plano cambia, descarta la serie; repite como máximo dos veces. Compara solo una serie válida con S2: 35,21 MiB Private, 0,046 % CPU, 577 handles y GDI/USER 63/34.
6. Cierra solo el MacDock del PID de prueba. Conserva el resultado fuera del repositorio y documenta si la toma sigue pendiente.
