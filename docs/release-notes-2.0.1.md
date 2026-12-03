# Notas de la Versión — openDynamic v2.0.1

> **Fecha de Publicación:** 2026-10-23  
> **Tipo de Versión:** Actualización de Mantenimiento y Rendimiento (Parche v2.0.1)  
> **Compatibilidad:** 100% compatible con v2.0.0 y v1.0.0 (sin cambios en el esquema de configuración).

---

## Resumen Ejecutivo

openDynamic **v2.0.1** es una actualización de estabilidad, seguridad y rendimiento posterior a la auditoría del lanzamiento mayor v2.0.0. Corrige tres puntos identificados en revisiones técnicas externas (P1, P2 y P3), eliminando pausas síncronas en el renderizado de animaciones, blindando los flujos de integración continua contra manipulaciones de la cadena de suministro y garantizando contención estricta de errores en todos los manejadores asíncronos.

---

## ¿Qué cambia en esta versión?

### 1. Fluidez Total en Animaciones y Retiro de GC Agresivo (P1 — ADR-032)
En la versión 2.0.0, cada vez que la Dynamic Island se ocultaba tras una animación, se invocaba de manera forzada una recolección completa de memoria (`GC.Collect` gen2 con compactación del Large Object Heap) en el hilo de interfaz de usuario de WPF. 
- **El problema:** La medición empírica reveló pausas en el despachador de interfaz de hasta **9.33 ms**, provocando microtirones (*frame hitching*) en pantallas de 60 Hz a 144 Hz.
- **La solución:** Se eliminó por completo dicha llamada forzada. Las animaciones al colapsar se ejecutan ahora con fluidez absoluta a la tasa de refresco nativa de tu monitor.
- **Nota honesta sobre las cifras de memoria:** Al no forzar al recolector a compactar artificialmente el heap en cada interacción, la memoria privada comprometida del proceso en estado de reposo se sitúa en **~45.3 MB** (un incremento marginal y honesto de tan solo **~3.3 MB** frente a la versión 2.0.0, muy por debajo de nuestro presupuesto estricto de 80 MB). En sesiones continuas de uso real, la memoria privada resulta incluso menor (~41.0 MB) gracias a la optimización generacional nativa de .NET 10. La regla de oro de **0% de CPU y 0 temporizadores en reposo** sigue cumpliéndose al 100%.

### 2. Seguridad en la Cadena de Suministro de CI/CD (P2)
- **Fijación por Commit SHA:** Todas las acciones de GitHub utilizadas en los flujos de integración y publicación (`actions/checkout`, `actions/setup-dotnet` y `softprops/action-gh-release`) han sido fijadas a hashes SHA de 40 caracteres inmutables, protegiendo las compilaciones automáticas contra ataques de reemplazo de etiquetas.
- **Monitoreo con Dependabot:** Se incorpora `.github/dependabot.yml` para auditar y recibir actualizaciones semanales verificables de paquetes NuGet y acciones de GitHub.
- **Mínimo Privilegio:** Los permisos del token de GitHub se mantienen en solo lectura en CI, requiriéndose permisos de escritura exclusivamente en el trabajo de publicación de artefactos.

### 3. Mayor Estabilidad en Manejadores Asíncronos (P3)
- Todos los manejadores `async void` de integración multimedia (`MediaService`, `WinRtMediaSession`) y de capturas de pantalla (`ScreenshotExpandedView`) han sido envueltos en bloques protectores `try/catch`. Si un reproductor multimedia o servicio del sistema experimenta un fallo inesperado, el error se registra de forma segura y estructurada en Serilog sin comprometer la ejecución de openDynamic.
- Las tareas en segundo plano de disparar y olvidar (`Task.Run`) en el apagado programado, detección de dispositivos USB (`DeviceService`) y conmutación de endpoints de audio (`VolumeService`) cuentan ahora con captura y registro de excepciones.
- Las cancelaciones normales por apagado (`OperationCanceledException`) u objetos liberados (`ObjectDisposedException`) se manejan limpiamente sin ensuciar los registros.

---

## Compatibilidad y Migración

- **Compatibilidad 100% Garantizada:** No se han introducido cambios destructivos ni modificaciones en el formato de `settings.json` (`CurrentSchemaVersion = 14`).
- **Tus Ajustes se Conservan:** Al actualizar desde `v2.0.0` o `v1.0.0`, todas tus configuraciones, atajos de teclado, widgets habilitados y prioridades se mantienen intactos.

---

## Instrucciones de Actualización

### Vía Instalador (Recomendado)
1. Cierra openDynamic desde el icono de la bandeja del sistema (*clic derecho > Salir de openDynamic*).
2. Descarga y ejecuta el instalador oficial `openDynamic-setup.exe` correspondiente a la v2.0.1.
3. El instalador detectará la instalación previa y actualizará los binarios respetando íntegramente tu configuración en `%AppData%\openDynamic`.

### Vía Paquete Portátil (ZIP)
1. Cierra la aplicación si se encuentra en ejecución.
2. Descarga `openDynamic-portable-win-x64.zip` y extrae los archivos sobre tu carpeta actual de openDynamic, sobrescribiendo los binarios.
3. Tu configuración guardada en `%AppData%\openDynamic` no se modificará.

---

## Verificación de Integridad

Los hashes criptográficos SHA-256 de los binarios distribuidos se publican en el archivo `SHA256SUMS.txt` en el repositorio oficial de GitHub:

```powershell
Get-FileHash -Path openDynamic-setup.exe -Algorithm SHA256
Get-FileHash -Path openDynamic-portable-win-x64.zip -Algorithm SHA256
```
