# Auditoría Técnica Completa — openDynamic (`v2.0.0`)

**Fecha:** 2026-11-15  
**Rama de trabajo:** `audit/fixes` (creada desde `main`)  
**Alcance:** Solución completa `openDynamic.sln` (`OpenDynamic.Core`, `OpenDynamic.App`, `OpenDynamic.Tests`), instalador Inno Setup (`installer/setup.iss`), scripts de apoyo y flujos de CI/CD (`.github/workflows/`).

---

## 1. Resumen Ejecutivo

`openDynamic` presenta una arquitectura limpia basada en separación estricta entre lógica pura agnóstica de plataforma (`OpenDynamic.Core`, `net10.0`) y host nativo Windows/WPF (`OpenDynamic.App`, `net10.0-windows10.0.19041.0`), sin presencia de hooks globales de bajo nivel (`WH_MOUSE_LL`/`WH_KEYBOARD_LL`) ni polling ocioso en reposo. No obstante, la auditoría identificó problemas críticos y altos en concurrencia inter-hilos (`TimerCollection` -> UI y captura WASAPI), durabilidad ante cortes eléctricos en persistencia (`settings.json` y `timers.json`), accesibilidad en Alto Contraste claro, ciclos de vida de widgets transitorios/expandibles y retención de recursos/handles tras cierre o cambios de sesión.

Durante la Fase 3 se aplicaron **38 commits atómicos** sobre `audit/fixes` resolviendo los **4 hallazgos críticos**, los **18 hallazgos altos** (más una corrección de claves de propiedad WinRT Bluetooth detectada al ejecutar la prueba real en frío de Fase 4) y la mayoría de los hallazgos medios y bajos sin alterar el diseño visual ni eliminar funciones existentes. En Fase 4, el formateo (`.editorconfig`), las compilaciones en **Debug** y **Release** (`0` advertencias, `0` errores), el arranque en frío (`--smoke-test`) y la suite completa de pruebas (**653 / 653** superadas frente a la línea base de **619 / 619**) pasaron íntegramente.

---

## 2. Tabla de Hallazgos

> Leyenda de severidad: 🔴 **Crítico** | 🟠 **Alto** | 🟡 **Medio** | 🟢 **Bajo**

| ID | Severidad | Archivo:línea | Descripción | Estado |
|---|---|---|---|---|
| **C-01** | 🔴 Crítico | `AccessibilityThemeManager.cs:46`, `SettingsWindow.xaml`, `IslandView.xaml.cs` | Alto Contraste roto en temas claros (fondo negro fijo con texto del sistema negro), mezcla de tarjetas `#1C1E24` y borde de carátula sobrescribiendo `AppBorderBrush`. | **Corregido** (`7723fd1`) |
| **C-02** | 🔴 Crítico | `TimerCollection.cs:377`, `TimerWidget.cs:418` | Acceso cruzado de hilos: `_backgroundTimer` dispara eventos en `ThreadPool` y `TimerWidget` mutaba controles/timers WPF sin `Dispatcher`. | **Corregido** (`d1bea7e`) |
| **C-03** | 🔴 Crítico | `AudioSpectrumService.cs:226` | Condición de carrera entre `OnDataAvailable` y `StopCapture_NoLock` sobre `_capture`, buffers de bandas sin sincronizar y `_fallbackToSimulated` permanente. | **Corregido** (`9da7990`) |
| **C-04** | 🔴 Crítico | `SettingsService.cs:109`, `SettingsService.cs:334` | Escritura atómica sin `Flush(true)`, sobrescritura incondicional de `.bak` sin recuperación, pérdida de propiedades si falta `SchemaVersion`, y `SettingsChanged` dentro de `lock`. | **Corregido** (`38faa3e`) |
| **A-01** | 🟠 Alto | `SettingsViewModel.cs:674`, `SettingsWindow.xaml.cs:42` | `RefreshMonitors()` limpiaba `AvailableMonitors`, provocando que el `ComboBox` `TwoWay` empujara `-1` y corrompiera `TargetMonitorIndex` hacia `0`. | **Corregido** (`4cc7124`) |
| **A-02** | 🟠 Alto | `BatteryWidget.cs:165`, `EnergySaverWidget.cs:107` | `_wasExpanded` quedaba bloqueado en `true` si el widget salía de `Expanded` vía `SetDisplayState`, silenciando alertas futuras. | **Corregido** (`a4ad1d3`) |
| **A-03** | 🟠 Alto | `ClipboardWidget.cs:238`, `ScreenshotWidget.cs:556` | Avisos quedaban activos permanentemente y retenían `CurrentThumbnail` si salían de `Expanded` sin pasar por `OnCollapse()`. | **Corregido** (`c5669dc`) |
| **A-04** | 🟠 Alto | `IslandOrchestrator.cs:529`, `IslandWidgetBase.cs` y 8 widgets | Carrera en `DispatcherTimer.Tick` leyendo/anulando campo mutable `_transientTimer` y falta de guarda `> 0` en duraciones de `Volume`/`Battery`. | **Corregido** (`c765a1d`) |
| **A-05** | 🟠 Alto | `TimerPersistenceService.cs:111` | `Restore()` borraba `timers.json` prematuramente, omitía validar duraciones/`Id`/capacidad y `Save()` carecía de `Flush(true)` y respaldo corrupto. | **Corregido** (`afcd6d1`) |
| **A-06** | 🟠 Alto | `TimerCollection.cs:160`, `TimerController.cs:219`, `StopwatchController.cs:96` | Falta de sincronización en controladores frente a `UpdateTick()`, `dueTime` sin acotar (>49.7 días) y overflow `(int)TotalSeconds` en formatos de tiempo. | **Corregido** (`fb351a5`) |
| **A-07** | 🟠 Alto | `PrivacyAccessAggregator.cs:80`, `PrivacyAccessAggregator.cs:256` | Ventana TOCTOU en `UpdateIgnoredApps` al liberar `_syncLock` antes de reprocesar y `NullReferenceException` potencial si `entry.AppId` es `null`. | **Corregido** (`60a7d91`) |
| **A-08** | 🟠 Alto | `MediaExpandedView.xaml.cs:296`, `VolumeExpandedView.xaml.cs:1` | `MouseLeftButtonUp` burbujeaba y colapsaba la isla tras arrastrar sliders; `OnProgressTrackMouseMove` enviaba seek en cada píxel sin captura de ratón. | **Corregido** (`e2eb8d2`) |
| **A-09** | 🟠 Alto | `MediaCompactView.xaml:39`, `StopwatchCompactView.xaml:32`, `TimerExpandedView.xaml:82` | `Converter={x:Null}` sobre propiedades `Visibility`, `ProgressBar.Value` en `TwoWay` de solo lectura, altura > `185` DIP y `TimerDisplayItem` sin `INotifyPropertyChanged`. | **Corregido** (`e970ea8`) |
| **A-10** | 🟠 Alto | `IslandView.xaml`, `IslandView.xaml.cs:243` | Recorte del punto de micrófono en modo `Split` cuando coexistían cámara y micrófono sobre ancho insuficiente del satélite. | **Corregido** (`d889889`) |
| **A-11** | 🟠 Alto | `SettingsViewModel.cs:542`, `TimerWidget.cs:212`, `TimingUiCoordinator.cs:55` | Fuga de suscripciones en `SettingsViewModel` (sin `IDisposable`), `TimerWidget` sin `UnregisterAll` y `TimingUiCoordinator` tickeando con widgets ocultos. | **Corregido** (`910d630`) |
| **A-12** | 🟠 Alto | `MediaService.cs:80`, `WinRtMediaSession.cs:91` | Recreación de sesión GSMTC aun siendo la misma, handlers `async void` sin protección externa ni comprobación de `_isDisposed`, y miniatura sin `DecodePixelWidth`. | **Corregido** (`b91579f`) |
| **A-13** | 🟠 Alto | `VolumeService.cs:194`, `VolumeService.cs:343` | Callbacks NAudio podían re-instanciar `MMDeviceEnumerator` tras `Dispose()` y faltaba limpiar `DefaultDeviceChanged`. | **Corregido** (`e55300c`) |
| **A-14** | 🟠 Alto | `ScreenshotFileFilter.cs:252` | Detección incompleta de symlinks/junctions: solo inspeccionaba el archivo y padre inmediato sin recorrer toda la cadena de ancestros hasta la raíz vigilada. | **Corregido** (`02db3f9`) |
| **A-15** | 🟠 Alto | `HotkeyParser.cs:79`, `HotkeyService.cs:69` | `UpdateHotkey` eliminaba el atajo anterior antes de validar/registrar el nuevo y `HotkeyParser` aceptaba teclas individuales sin modificadores (`"A"`), además de rama muerta. | **Corregido** (`7eba6f4`) |
| **A-16** | 🟠 Alto | `App.xaml.cs:45`, `App.xaml.cs:309` | Instancias secundarias o duplicadas ejecutaban `AccessibilityThemeManager.Initialize()`, resolvían servicios DI y ejecutaban `SaveImmediate()` en `OnExit`. | **Corregido** (`ea144b4`) |
| **A-17** | 🟠 Alto | `installer/setup.iss:133` | `InitializeSetup` devolvía `True` tras lanzar descarga de .NET 10, `CurUninstallStepChanged` bloqueaba desinstalación silenciosa con `MsgBox` y faltaba limpieza `[UninstallDelete]`. | **Corregido** (`087874d`) |
| **A-18** | 🟠 Alto | `ScreenshotWidget.cs:451`, `ClipboardWidget.cs:125`, `ClipboardExpandedView.xaml` | Colapso por hover durante `FileDrop` de capturas y exposición de vista previa textual en `ClipboardExpandedView` aun con `ShowClipboardPreview=false`. | **Corregido** (`a28fa29`) |
| **M-01** | 🟡 Medio | `IslandWindow.xaml.cs:609`, `SettingsViewModel.cs` | Doble manejo `WM_POWERBROADCAST` + `PowerModeChanged`, re-orquestación doble en hover y reposicionamiento completo innecesario en toggles de privacidad. | **Corregido** (`4ee2b8a`) |
| **M-02** | 🟡 Medio | `TrayIconManager.cs:265`, `WindowPositioner.cs:145` | "Reiniciar Posición" incompleto (`ScaleFactor`/`CapsuleHeight`), `SWP_SHOWWINDOW` mostrando ventana oculta y sobrescritura de `TargetMonitorIndex` en desconexión temporal. | **Corregido** (`cd74ccd`) |
| **M-03** | 🟡 Medio | `FullscreenWatcher.cs:217` | Falso positivo multi-monitor cuando `foregroundMonitor == IntPtr.Zero` y limpieza de evento posterior a `Stop()` en `Dispose()`. | **Corregido** (`1938f7f`) |
| **M-04** | 🟡 Medio | `MediaWidget.cs:485`, `IslandWidgetBase.cs` y 4 widgets transitorios | Carrera de actualización de color acento asíncrona, cierre del Singleton `AudioSpectrumService` al disponer widget y falta de pausa transitoria al expandir `Volume`/`Device`/`Network`/`Privacy`. | **Corregido** (`8ff9dd5`) |
| **M-05** | 🟡 Medio | `DeviceService.cs:422`, `HardwareWidget.cs:284`, `HardwareService.cs` | Petición AEP Bluetooth incompleta + error de sintaxis WinRT PKEY corregido en Fase 4 (`1806fb3`), intervalo en `HardwareWidget` sin `Dispatcher` y contadores GPU obsoletos. | **Corregido** (`9a783a3`, `1806fb3`) |
| **M-06** | 🟡 Medio | `ScreenshotWatcherService.cs:282`, `TimerWidget.cs:146`, `StopwatchWidget.cs:53` | Doble decodificación de bitmap con miniaturas desactivadas, mapa de deduplicación sin poda, pinceles sin caché/congelar; caché de `UserControl` en 11 widgets descartada intencionalmente. | **Corregido (parcial)** (`fab36e8`) |
| **M-07** | 🟡 Medio | `IslandView.xaml.cs:308`, vistas XAML de widgets | Carrera en `TransitionContent` y fade-out de satélite fijo en 180 ms corregidos; adaptaciones High Contrast aplicadas (`7723fd1`). Detalles menores hexadecimales en tema oscuro estándar mantenidos. | **Corregido (parcial)** (`8fb9b9d`, `7723fd1`, `e970ea8`) |
| **M-08** | 🟡 Medio | `SettingsViewModel.cs:812`, `SettingsWindow.xaml:494` | `ResetAllDefaults` omitía opciones media, `EnableGpuMonitoring` activo sin monitorización y solapamiento de umbrales de batería (`Critical >= Low`). | **Corregido** (`bb15214`) |
| **M-09** | 🟡 Medio | `DominantColorExtractor.cs:23`, `SwipeGestureDetector.cs:78`, `Spring.cs:75`, `VolumeCalculator.cs:64`, `IslandPositionCalculator.cs:25` | Guardas insuficientes frente a `NaN`/`Infinity`, división entre cero cuando `targetSampleSize <= 0`, sub-stepping ilimitado en `Spring` y documentación desalineada en `IslandPositionCalculator`. | **Corregido** (`cbdc029`) |
| **M-10** | 🟡 Medio | `NetworkAlertPolicy.cs:99`, `FileStabilityPolicy.cs:41`, `AutostartServiceCore.cs:41`, `DeviceCategoryClassifier.cs:63`, `ClipboardHistoryManager.cs:77`, `ScreenshotHistory.cs:67` | Llamadas post-dispose y `.Clear()` total en `NetworkAlertPolicy`, `PollInterval <= 0` en `FileStabilityPolicy`, parsing de ruta con args en autostart, falso positivo `"anc"` en `"Advanced"`, I/O bajo `lock` en `ScreenshotHistory`. | **Corregido** (`82587df`) |
| **M-11** | 🟡 Medio | `ScreenshotWidget.cs:394` | Invocación de `explorer.exe /select,"..."` con interpolación de cadena y handles `Process` sin liberar; reemplazado por `SHOpenFolderAndSelectItems` Win32 y `using` en `Process.Start`. | **Corregido** (`729afa6`) |
| **M-12** | 🟡 Medio | `ci.yml:4`, `THIRD-PARTY-NOTICES.md:28`, `medir-rendimiento-v2.ps1`, `OpenDynamic.App.csproj:8` | Disparador `push` duplicado en `ci.yml`, versiones de prueba desfasadas en avisos de terceros, script PowerShell 5.1 sin BOM UTF-8; acción dual `<Resource>`+`<Content>` de `app.ico` conservada intencionalmente. | **Corregido (parcial)** (`149ec3a`) |
| **M-13** | 🟡 Medio | `tests/OpenDynamic.Tests/` | +34 pruebas añadidas en `OpenDynamic.Core` (`619` -> `653`), pero sigue faltando cobertura automatizada para `OpenDynamic.App` (`SettingsViewModel` / UI WPF). | **Pendiente (parcial)** |
| **B-01** | 🟢 Bajo | `IslandDebugWindow.cs:288` | Instanciación repetida de `Process.GetCurrentProcess()` sin `Dispose`, handler de `_telemetryTimer.Tick` anónimo y botones sin `Focusable="False"` / nombre de automatización. | **Corregido** (`481d075`) |
| **B-02** | 🟢 Bajo | `IslandAnimator.cs:200`, `IslandWidgetBase.cs` y 8 widgets | Duplicación de paso de resortes entre `Step`/`OnRendering` y lógica repetida de timers transitorios en 8 widgets. | **Corregido** (`c765a1d`, `379b06c`) |
| **B-03** | 🟢 Bajo | `MediaCompactView.xaml.cs`, `MediaExpandedView.xaml.cs` | Duplicación menor del bucle `CompositionTarget.Rendering` (33 ms) para visualización de espectro entre vistas compacta y expandida. | **Pendiente** |
| **B-04** | 🟢 Bajo | `SettingsWindow.xaml:1467`, `THIRD-PARTY-NOTICES.md`, `docs/arquitectura.md` | Texto de versión heredado, versiones de paquetes de pruebas desactualizadas y discrepancias en diagrama/prioridades/API de `docs/arquitectura.md`. | **Corregido** (`7723fd1`, `149ec3a`, `554386d`) |
| **D-01** | 🟢 Bajo *(Info)* | `AppSettings.cs:76`, `SettingsViewModel.cs` | `ScaleFactor` sin enlazar en `SettingsWindow.xaml` (reservado para compatibilidad JSON v14 y extensibilidad futura). | **Requiere decisión** *(preservado por confirmación)* |
| **D-02** | 🟢 Bajo *(Info)* | `TargetMonitorMode.cs`, `WindowPositioner.cs:19` | Enum `TargetMonitorMode` (`Cursor`) sin selector visible en UI. | **Requiere decisión** *(preservado por confirmación)* |

---

## 3. Lista de Cambios Realizados y Commits Asociados

En orden cronológico de aplicación sobre `audit/fixes` (desde la base `main`):

1. **`7723fd1`** — `fix(a11y): adapt theme brushes and views for light and dark high contrast` (`C-01`, `B-04` pie de Ajustes): Soporte dinámico de `SystemColors` para Alto Contraste claro/oscuro, preservando tema oscuro estándar cuando está desactivado.
2. **`d1bea7e`** — `fix(timer): marshal TimerCollection background events to UI dispatcher` (`C-02`): Despacho seguro al hilo UI de los eventos en segundo plano de `TimerCollection` en `TimerWidget`.
3. **`9da7990`** — `fix(audio): synchronize WASAPI capture teardown, read decay, and fallback recovery` (`C-03`): Sincronización de captura/buffers WASAPI en `AudioSpectrumService` y recuperación ante fallos transitorios de dispositivo.
4. **`38faa3e`** — `fix(settings): harden atomic flush, last-good recovery, migration field preservation, and lock-free notifications` (`C-04` + tests): `Flush(true)` en disco, recuperación desde `.bak` válido, migración segura sin pisar campos explícitos si falta `SchemaVersion`, y notificación `SettingsChanged` fuera de lock.
5. **`4cc7124`** — `fix(settings): preserve TargetMonitorIndex when refreshing monitor list` (`A-01`): Protección de `TargetMonitorIndex` durante la recarga de `AvailableMonitors`.
6. **`a4ad1d3`** — `fix(widgets): reset _wasExpanded when Battery and EnergySaver leave expanded state` (`A-02`): Restablecimiento de `_wasExpanded` en `SetDisplayState` cuando abandonan modo expandido.
7. **`c5669dc`** — `fix(widgets): release expanded state and thumbnails when Clipboard or Screenshot leave expanded mode` (`A-03`): Desactivación limpia y liberación de miniaturas en `ClipboardWidget` y `ScreenshotWidget` al salir de `Expanded`.
8. **`c765a1d`** — `fix(timers): prevent null dereference and races in widget/orchestrator transient timers` (`A-04`, `B-02`): Helper común `StartSafeTimer`/`StopSafeTimer` en `IslandWidgetBase` e identidad de timer en `IslandOrchestrator` y 8 widgets transitorios.
9. **`afcd6d1`** — `fix(timer): harden TimerPersistenceService flush, corrupt backup, validation, and safe restore` (`A-05` + tests): `Flush(true)`, respaldo `.bak` si el JSON está corrupto, validación de datos restaurados y retención del archivo hasta confirmar el arranque/re-guardado.
10. **`fb351a5`** — `fix(timing): synchronize TimerCollection/TimerController/StopwatchController and clamp overflows` (`A-06` + tests): Sincronización en controladores, tope en `dueTime` del `Timer` y formateo seguro sin desbordamiento de `int`.
11. **`60a7d91`** — `fix(privacy): guard null AppId and eliminate TOCTOU race in UpdateIgnoredApps` (`A-07` + tests): Validación de `AppId` nulo y atomicidad en `UpdateIgnoredApps`.
12. **`e2eb8d2`** — `fix(widgets): capture mouse during seek drag and block slider mouse-up collapse` (`A-08`): Captura de puntero durante búsqueda en `MediaExpandedView` y bloqueo de colapso por `MouseLeftButtonUp` sobre sliders.
13. **`e970ea8`** — `fix(views): replace null bool-to-visibility converters, fix timer layout bindings and focusability` (`A-09`): Conversor `BooleanToVisibilityConverter`, `INotifyPropertyChanged` en `TimerDisplayItem`, ajuste de diseño de `TimerExpandedView` (`<= 185` DIP) y `Focusable="False"`.
14. **`d889889`** — `fix(views): widen Split satellite notch to prevent clipping when camera and mic dots coexist` (`A-10`): Ajuste de geometría del satélite `Split` en `IslandView.xaml.cs`.
15. **`910d630`** — `fix(lifecycle): dispose SettingsViewModel event subscriptions and gate timing UI ticks by visibility` (`A-11`): Implementación de `IDisposable` y marshaling en `SettingsViewModel`, `UnregisterAll` en `TimerWidget` y gating por visibilidad en `TimingUiCoordinator`.
16. **`b91579f`** — `fix(media): preserve unchanged GSMTC sessions, guard async disposal, and bound thumbnail decode width` (`A-12`): Reutilización real de `WinRtMediaSession` sin cambios, protección `try/catch` + `_isDisposed` en async void/callbacks y `DecodePixelWidth` acotado.
17. **`e55300c`** — `fix(volume): prevent post-dispose MMDeviceEnumerator re-creation and clear DefaultDeviceChanged` (`A-13`): Guardas `_isDisposed` en callbacks NAudio y limpieza de `DefaultDeviceChanged` en `Dispose()`.
18. **`02db3f9`** — `fix(security): walk ancestor directory chain for reparse-point escapes in ScreenshotFileFilter` (`A-14` + test): Recorrido completo de ancestros y raíces vigiladas contra reparse points/junctions.
19. **`7eba6f4`** — `fix(hotkeys): validate modifiers, reject duplicates/empty tokens, and rollback failed registration` (`A-15` + tests): Exigencia de modificadores en `HotkeyParser`, rechazo de duplicados/vacíos y restauración del atajo previo en `HotkeyService` si falla la validación o registro Win32.
20. **`ea144b4`** — `fix(app): guard duplicate instance exit and shutdown theme listener` (`A-16`): Cierre limpio sin resolver ni guardar DI en instancias secundarias y llamada a `AccessibilityThemeManager.Shutdown()`.
21. **`087874d`** — `fix(installer): prevent silent uninstall hang and abort setup when runtime download requested` (`A-17`): `[UninstallDelete]` para limpiar `{app}\*`, aborto controlado si falta .NET 10 y supresión de `MsgBox` en modos silenciosos de `setup.iss`.
22. **`a28fa29`** — `fix(widgets): prevent drag collapse on screenshot FileDrop and respect clipboard preview privacy` (`A-18`): Protección de estado durante `DoDragDrop` en `ScreenshotWidget`/`IslandWindow` y ocultación real de vista previa en `ClipboardExpandedView` cuando `ShowClipboardPreview=false`.
23. **`4ee2b8a`** — `fix(window): deduplicate power events, clean hover re-entry, and avoid repositioning on privacy toggles` (`M-01`): Deduplicación de eventos de energía, limpieza de hover re-entry y actualización directa de indicadores de privacidad/pantalla completa.
24. **`cd74ccd`** — `fix(window): reset scale and height on tray reset and avoid showing hidden window or overwriting monitor index` (`M-02`): Restablecimiento completo de geometría desde bandeja, respeto a visibilidad actual en `PositionWindow` y conservación de `TargetMonitorIndex` en desconexiones temporales de monitor.
25. **`1938f7f`** — `fix(window): avoid false fullscreen match on null monitor and clear event before stopping on dispose` (`M-03`): Exigencia de `foregroundMonitor != IntPtr.Zero` y limpieza de `FullscreenChanged` antes de `Stop()`.
26. **`8ff9dd5`** — `fix(widgets): pause transient timers when expanded, guard media accent race, and avoid disposing singleton spectrum service` (`M-04`): Pausa de expiración transitoria al expandir en `Volume`/`Device`/`Network`/`Privacy`, guardia por generación en `UpdateAccentColorAsync`, y eliminación de `Dispose()` sobre el Singleton `AudioSpectrumService`.
27. **`9a783a3`** — `fix(devices,hardware): request BT class/battery AEP keys, cancel fallback delay, marshal interval update, and refresh stale GPU counters` (`M-05`): Solicitud de propiedades AEP Bluetooth, cancelación del timer de respaldo en `DeviceService`, despacho al UI thread en `HardwareWidget` y refresco con enfriamiento de contadores GPU obsoletos en `HardwareService`.
28. **`fab36e8`** — `fix(perf): skip thumbnail pixel decode when disabled, prune watcher dedupe map, and cache timing status brushes` (`M-06`): Decodificación solo de cabecera cuando no se requieren miniaturas, poda en `_recentlyProcessedUtc` y caché estática congelada de pinceles en `TimerWidget`/`StopwatchWidget`.
29. **`8fb9b9d`** — `fix(views): align satellite fade-out with motion profile and guard mid-fade-out ViewModel switch` (`M-07`): Alineación de `StartSatelliteFadeOut` con `CrossFadeOutDurationMs` del perfil activo y guardia de objetivo en `TransitionContent`.
30. **`bb15214`** — `fix(settings): sync media defaults on reset, enforce low/critical battery invariant, and disable GPU checkbox when monitoring off` (`M-08`): Sincronización de valores multimedia en `ResetAllDefaults`, invariante `Critical < Low` y bloqueo visual de GPU cuando la monitorización de hardware está inactiva.
31. **`cbdc029`** — `fix(core): guard non-finite inputs, sample size division, and numeric bounds` (`M-09` + 7 tests): Protecciones contra `NaN`/`Infinity`, `targetSampleSize <= 0`, overflow de `stride` y límites de sub-stepping en Core.
32. **`82587df`** — `fix(core): harden policy disposal, bounds, token matching, and lock-free screenshot checks` (`M-10` + 7 tests): Guardas `_isDisposed` y poda en `NetworkAlertPolicy`, validación de intervalos positivos en `FileStabilityPolicy`, extracción segura de rutas con argumentos en `AutostartServiceCore`, coincidencia por límites de palabra en tokens cortos de `DeviceCategoryClassifier` y verificación de disco sin bloqueo en `ScreenshotHistory.GetRecentEntries`.
33. **`729afa6`** — `fix(screenshots): reveal file in Explorer via SHOpenFolderAndSelectItems and dispose shell process handle` (`M-11`): Reemplazo de `explorer.exe /select,"..."` con `NativeMethods.RevealFileInExplorer` (`SHOpenFolderAndSelectItems`) y disposición de handles `Process`.
34. **`149ec3a`** — `chore(ci): sync notice versions, scope push CI to main, and add UTF-8 BOM to perf script` (`M-12`, `B-04`): Ajuste de trigger `push` en `.github/workflows/ci.yml`, actualización de versiones de prueba en `THIRD-PARTY-NOTICES.md` y codificación UTF-8 con BOM en `scripts/medir-rendimiento-v2.ps1`.
35. **`481d075`** — `fix(debug): dispose process handle, unsubscribe telemetry tick, and set non-focusable button metadata` (`B-01`): Disposición de `Process` en `IslandDebugWindow`, desuscripción de `OnTelemetryTick` y `Focusable = false` + `AutomationProperties.Name`.
36. **`379b06c`** — `refactor(animation): reuse Step in OnRendering and extract ConfigureSpring helper` (`B-02`): Eliminación de duplicación de integración de resortes en `IslandAnimator`.
37. **`554386d`** — `docs(architecture): sync widget count, priority table, diagram nodes, and widget API examples` (`B-04`): Sincronización de diagrama Mermaid, dimensiones expandidas (`400x185` DIP), tabla `ActivityPriority` y guía `IslandWidgetBase` en `docs/arquitectura.md`.
38. **`1806fb3`** — `fix(devices): use valid Windows AEP CoD/battery property keys and catch COMException fallback` (verificación Fase 4 / `M-05`): Corrección de `System.Devices.Aep.Bluetooth.Cod.Major` y `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2` validados contra `propsys.dll` + captura de `COMException` en el respaldo de `DeviceService.StartBluetoothWatcher()`, eliminando el `COMException 0x8002802B` observado durante la prueba inicial `--smoke-test`.

---

## 4. Problemas Pendientes y Por Qué No Se Corrigieron

1. **Cobertura automatizada de `OpenDynamic.App` (`M-13`):** `OpenDynamic.Tests` compila intencionalmente sobre `net10.0` puro (sin WPF ni APIs Win32/WinRT) para probar `OpenDynamic.Core` de forma multiplataforma. Añadir pruebas automatizadas para `SettingsViewModel`, `IslandWindow` y los widgets requiere crear un proyecto `OpenDynamic.Tests.App` (`net10.0-windows10.0.19041.0`) con soporte STA/Dispatcher, lo cual excedía el alcance de refactorización acotada de esta auditoría.
2. **Caché de `UserControl` en vistas de widgets (`M-06`):** Se mantuvo la instanciación bajo demanda en `CreateCompactView()` / `CreateExpandedView()` tras confirmar en Fase 3 evitar caché agresiva de controles WPF que pudiera retener estado visual o enlaces obsoletos entre transiciones.
3. **Bucle compartido de `CompositionTarget.Rendering` entre vistas de espectro (`B-03`):** `MediaCompactView.xaml.cs` y `MediaExpandedView.xaml.cs` conservan su suscripción local independiente de 33 ms para mantener vistas autocontenidas sin introducir una jerarquía base acoplada.
4. **`ScaleFactor` y `TargetMonitorMode` (`D-01`, `D-02`) y `app.ico` dual (`M-12`):** Conservados explícitamente tras confirmación para mantener compatibilidad con esquemas JSON v14, pruebas existentes y carga de icono desde `Resources` tanto empaquetado como suelto en disco. Tampoco se amplió la regla `git grep` del CI fuera de `src/` y `tests/` ni se alteraron estilos hexadecimales del tema oscuro estándar en vistas secundarias (`M-07`) para respetar el diseño visual actual.

---

## 5. Recomendaciones a Futuro (Priorizadas)

1. **Crear proyecto de pruebas `OpenDynamic.Tests.App` (`net10.0-windows`):** Incorporar tests unitarios STA para `SettingsViewModel` (regresión de monitores, restablecimiento de valores, umbrales), `TimerWidget` y transiciones de `IslandOrchestrator`.
2. **Automatizar pruebas de Alto Contraste y DPI multi-monitor en checklist de release:** Validar visualmente los temas claros y oscuros de Alto Contraste de Windows y escalados mixtos (100% / 125% / 150%) antes de cada etiqueta de versión.
3. **Evaluar activación o retiro formal de `ScaleFactor` y `TargetMonitorMode`:** Definir en la siguiente versión de esquema si se exponen en `SettingsWindow.xaml` o se deprecan explícitamente en migraciones.
4. **Consolidar colores temáticos restantes de vistas secundarias en recursos dinámicos:** Migrar gradualmente los `#FFFFFF` restantes en vistas expandidas del tema oscuro hacia `DynamicResource` semánticos compatibles con variantes de tema.
5. **Extender la verificación CI de términos heredados a `installer/` y `scripts/`:** Añadir esos directorios al paso de `git grep` de `.github/workflows/ci.yml` manteniendo la lista de exclusiones acotada si hubiera scripts históricos de limpieza.

---

## Anexo: Resultados de Verificación Final (Fase 4)

| Verificación | Línea base (Fase 1) | Resultado final (tras `1806fb3`) |
|---|---|---|
| **Formato (`dotnet format --verify-no-changes --no-restore`)** | Código `0` | **Código `0`** |
| **Build Debug (`dotnet build -c Debug --no-restore`)** | `0` adv., `0` err. | **`0` adv., `0` err.** |
| **Build Release (`dotnet build -c Release --no-restore`)** | `0` adv., `0` err. | **`0` adv., `0` err.** |
| **Suite de pruebas (`dotnet test -c Release --no-build`)** | `619 / 619` | **`653 / 653`** (`+34` pruebas, `0` fallos, `0` omitidas) |
| **Arranque en frío (`OpenDynamic.App.exe --smoke-test`)** | Bloqueado por instancia previa (`PID 17580`) | **Éxito (`EXIT_CODE=0`, ~3.1 s)**, watchers Bluetooth/Audio/Network/Privacy/Volume/Media/Hotkey activos y cierre limpio (`0` excepciones en log). |
| **Chequeo CI de términos prohibidos (`git grep` en `src/` y `tests/`)** | `0` coincidencias | **`0` coincidencias** (`exit 1` esperado en `git grep`) |
