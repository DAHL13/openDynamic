# Notas de la Versión — openDynamic v2.0.1

> **Fecha de Publicación:** 2026-12-02  
> **Tipo de Versión:** Actualización de Mantenimiento, Estabilidad y Rendimiento (Parche v2.0.1)  
> **Compatibilidad:** 100% compatible con v2.0.0 y v1.0.0 (sin cambios en el esquema de configuración `CurrentSchemaVersion = 14`).

---

## Resumen Ejecutivo

openDynamic **v2.0.1** consolida las correcciones de rendimiento, cadena de suministro y contención asíncrona (**P1–P3**) junto con todas las mejoras de concurrencia, durabilidad, accesibilidad, seguridad e interfaz derivadas de la **auditoría técnica completa (`AUDITORIA.md`)**, validado con **657 / 657 pruebas unitarias en verde** y `0` advertencias de compilación.

---

## ¿Qué cambia en esta versión?

### 1. Fluidez Total en Animaciones y Retiro de GC Agresivo (P1 — ADR-032)
En la versión 2.0.0, cada vez que la Dynamic Island se ocultaba tras una animación, se invocaba de manera forzada una recolección completa de memoria (`GC.Collect` gen2 con compactación del Large Object Heap) en el hilo de interfaz de usuario de WPF. 
- **El problema:** La medición empírica reveló pausas en el despachador de interfaz de hasta **9.33 ms**, provocando microtirones (*frame hitching*) en pantallas de 60 Hz a 144 Hz.
- **La solución:** Se eliminó por completo dicha llamada forzada en `IslandWindow.xaml.cs`. Las animaciones al colapsar se ejecutan ahora con fluidez absoluta a la tasa de refresco nativa de tu monitor.
- **Nota honesta sobre las cifras de memoria:** Al no forzar al recolector a compactar artificialmente el heap en cada interacción, la memoria privada comprometida del proceso en estado de reposo se sitúa en **~45.3 MB** (un incremento marginal de tan solo **~3.3 MB** frente a la versión 2.0.0, muy por debajo del presupuesto de 80 MB). En sesiones continuas de uso real, la memoria privada resulta incluso menor (~41.0 MB) gracias a la optimización generacional nativa de .NET 10. La regla de oro de **0% de CPU y 0 temporizadores en reposo** sigue cumpliéndose al 100%.

### 2. Seguridad en la Cadena de Suministro de CI/CD (P2)
- **Fijación por Commit SHA:** Todas las acciones de GitHub utilizadas en los flujos de integración y publicación (`actions/checkout`, `actions/setup-dotnet` y `softprops/action-gh-release`) han sido fijadas a hashes SHA de 40 caracteres inmutables, protegiendo las compilaciones automáticas contra ataques de reemplazo de etiquetas.
- **Monitoreo con Dependabot:** Se incorpora `.github/dependabot.yml` para auditar y recibir actualizaciones semanales verificables de paquetes NuGet y acciones de GitHub.
- **Mínimo Privilegio y Validación de Release:** Los permisos del token de GitHub se mantienen en solo lectura en CI, requiriéndose permisos de escritura exclusivamente en el trabajo de publicación de artefactos; el flujo `release.yml` valida consistencia de versión, formato `.editorconfig`, ausencia de restos heredados y compilación limpia antes de empaquetar.

### 3. Mayor Estabilidad en Manejadores Asíncronos (P3)
- Todos los manejadores `async void` de integración multimedia (`MediaService`, `WinRtMediaSession`) y de capturas de pantalla (`ScreenshotExpandedView`) cuentan con contención integral de excepciones (`OperationCanceledException`, `ObjectDisposedException` y registro estructurado seguro en Serilog).
- Las tareas en segundo plano (`Task.Run`) en el apagado programado (`App.xaml.cs`), detección de dispositivos USB (`DeviceService`) y conmutación de endpoints de audio (`VolumeService`) cuentan con guardas `_isDisposed` y captura segura de excepciones.
- Incorporadas 4 pruebas unitarias en `AsyncHandlerContainmentTests` demostrando el aislamiento de excepciones.

### 4. Endurecimiento Técnico e Interfaz (`AUDITORIA.md`)
- **Concurrencia y Ciclo de Vida (`C-02`, `C-03`, `A-04`..`A-07`, `A-11`..`A-13`):** Despacho seguro al hilo UI de `TimerCollection` en `TimerWidget`, sincronización completa de captura/buffers WASAPI con recuperación en `AudioSpectrumService`, reutilización segura de sesiones GSMTC sin recreación redundante, limpieza determinista de suscripciones en `SettingsViewModel` y pausa de temporizadores transitorios cuando una tarjeta está expandida.
- **Durabilidad en Disco (`C-04`, `A-05`):** Escritura atómica con `Flush(true)`, recuperación automática desde `.bak` válido y preservación de propiedades explícitas al migrar en `SettingsService` y `TimerPersistenceService`.
- **Accesibilidad e Interfaz (`C-01`, `A-01`, `A-08`..`A-10`, `A-18`):** Soporte integral para Alto Contraste claro y oscuro, corrección del enlace BAML de `MediaExpandedView.xaml`, aislamiento de cuarentena en `IslandOrchestrator.QuarantineWidget`, protección contra colapso accidental al arrastrar sliders o realizar `DragDrop`, respeto estricto de `ShowClipboardPreview=false` y preservación de `TargetMonitorIndex` al refrescar monitores.
- **Dispositivos, Seguridad de Rutas e Instalador (`A-14`..`A-17`, `M-05`, `M-11`):** Claves AEP WinRT Bluetooth válidas con respaldo seguro ante `COMException`, recorrido completo de ancestros contra *reparse points* en `ScreenshotFileFilter`, revelación nativa en Explorador mediante `SHOpenFolderAndSelectItems`, validación estricta de atajos en `HotkeyParser`/`HotkeyService` y mejoras de desinstalación silenciosa (`[UninstallDelete]`) en `installer/setup.iss` (`+34` pruebas unitarias adicionales en `OpenDynamic.Core`).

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
