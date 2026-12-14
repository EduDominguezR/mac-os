# Candidato a version 1.0

Fecha: 2026-12-12. Codigo: `4600350`, arbol `4508481` (solo documentacion despues).
Compilado con `build.ps1` desde el arbol limpio; sin version en el ejecutable (el proyecto nunca
tuvo cadena de version).

## Artefactos

| Archivo | Bytes | SHA-256 |
|---|---:|---|
| `dist\Instalar MacDock.exe` | 1.058.816 | `FBA729A309580FCD0E54CB8544B037D191AC086BB45A4E7F05830564F0524675` |
| `dist\Desinstalar MacDock.exe` | 1.058.816 | `FBA729A309580FCD0E54CB8544B037D191AC086BB45A4E7F05830564F0524675` |
| `dist\LEEME.txt` | 5.871 | `66DDEF70E950C894C0A91F1C334B85B38FD474DABC2997986381071A730CC7EE` |
| `dist\Inter-licencia-OFL.txt` | 4.377 | `5B9321A4298CFEB6B34354164A1C3AFC3DB114569984C502B9B35D988FD58C57` |
| `Releases\MacDock-Instalador.zip` | 921.796 | `3F3C9000C0DF1ABA52129C4840A758031505BA20E5473F9D4968341DBD67FF82` |
| `Releases\MacDock-Portable.zip` | 461.086 | `FF6EAC03DEBF86A175C8148E790D8ED0B53AB2EBA136A647630EF72C7A1EACEE` |

Los dos `.exe` de `dist\` son el mismo binario. El `MacDock.exe` dentro del zip portable y el del
zip instalador coincide con ese hash; el `LEEME.txt` del zip portable anuncia el mismo SHA-256
(comprobado extrayendo el zip).

Nota: `Releases\MacDock-Portable\` es una copia suelta anterior (09/12) que `build.ps1` no
regenera. El paquete valido es el zip.

## Verificado

- `build.ps1` termino con codigo 0.
- `Start-MpScan` sobre `build\MacDock.exe`: sin amenazas.
- Integridad de los dos zips y hash del ejecutable extraido.
- Regresion sobre la compilacion instrumentada `i4` (`19EF43E6...55111`, mismo codigo): T1, BH1,
  BH1-B, BH1-C, BH1-R, perfil SlowTick, movimiento de la Isla y banco de fotogramas, todas
  superadas. Reposo 35,96-36,72 MiB y 0,000 % de CPU; handles y GDI planos en 60 ciclos.
- Detalle de medidas en `docs/PERF3.md` (PERF3-B, BH1-C, PERF3-C).

## NO VERIFICADO

- El binario release no se ejecuto: la regresion se hizo sobre la compilacion de prueba del mismo
  codigo. Falta abrirlo en el escritorio real.
- Instalador: no se ejecuto `tools\instalar.ps1` ni `dist\Instalar MacDock.exe`.
- Raton y rueda reales sobre el cuadro de perifericos, DPI distintos de 100 %, Windows 10,
  audio/brillo reales y lector de pantalla.
- La firma digital del ejecutable no existe (igual que en las versiones anteriores).

## Pruebas manuales sugeridas

1. Portable: extraer el zip en una carpeta vacia, ejecutar `MacDock.exe` y comprobar Dock, lupa,
   pilas, reloj y perifericos.
2. Abrir el cuadro de perifericos con muchos dispositivos: rueda, flechas, AvPag/RePag, Inicio/Fin.
3. Isla: expandir, cambiar de panel y de caratula; comprobar que no queda ningun fotograma colgado.
4. Instalador: `tools\instalar.ps1` (cierra solo MacDock, respalda y confirma el SHA-256).
5. Comprobar el SHA-256 del ejecutable instalado contra el de esta tabla.
