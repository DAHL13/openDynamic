<div align="center">

<img src="./docs/assets/logo.svg" alt="openDynamic Logo" width="136" height="136" />

# openDynamic

**Dynamic Island / Upper Notch nativo, reactivo y ultraligero para Windows 10 y 11**

[![CI](https://github.com/DAHL13/openDynamic/actions/workflows/ci.yml/badge.svg)](https://github.com/DAHL13/openDynamic/actions/workflows/ci.yml)
[![Release](https://github.com/DAHL13/openDynamic/actions/workflows/release.yml/badge.svg)](https://github.com/DAHL13/openDynamic/actions/workflows/release.yml)
[![Version](https://img.shields.io/badge/Versi%C3%B3n-v2.0.1-2563EB)](./docs/release-notes-2.0.1.md)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/download)
[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011%20(x64)-0078D6?logo=windows)](https://www.microsoft.com/windows)
[![License: MIT](https://img.shields.io/badge/Licencia-MIT-10B981)](./LICENSE)
[![CPU Idle](https://img.shields.io/badge/CPU%20en%20Reposo-0.00%25-22C55E)](#rendimiento-y-privacidad)
[![Tests](https://img.shields.io/badge/Pruebas-657%2F657%20en%20verde-22C55E)](#compilaci%C3%B3n-y-desarrollo)

<br />

[Modelos del Panel](#modelos-del-panel-upper-notch-ui) •
[Características](#caracter%C3%ADsticas-principales) •
[Instalación](#instalaci%C3%B3n) •
[Atajos e Interacción](#atajos-de-teclado-e-interacci%C3%B3n) •
[Rendimiento y Privacidad](#rendimiento-y-privacidad) •
[Documentación](#arquitectura-y-documentaci%C3%B3n)

</div>

---

**openDynamic** transforma el borde superior de tu monitor en una muesca interactiva y contextual (**Upper Notch UI**) construida nativamente en **WPF y .NET 10**. Centraliza reproducción multimedia con espectro FFT real, control de volumen, batería, ahorro de energía, indicadores de cámara y micrófono, vista previa de capturas de pantalla, portapapeles seguro en RAM, temporizadores, cronómetro, hardware y reloj ambiental — todo impulsado por física de resortes a **60–144 FPS** y diseñado bajo arquitectura orientada a eventos con **0.00% de CPU en reposo**.

- **Estética Upper Notch nativa:** Anclada al bisel superior (`OffsetY = 0.0 DIP`) con soporte `PerMonitorV2` DPI, esquinas superiores ortogonales (`0 DIP`) e inferiores suavemente curvadas (`14–16 DIP`).
- **Cero impacto en reposo:** Sin bucles de sondeo (*polling*), sin temporizadores activos cuando está oculta y desuscripción automática del bucle de renderizado WPF al asentarse las animaciones.
- **Privacidad por diseño:** Cero telemetría, cero conexiones salientes, cero privilegios de administrador (`asInvoker`) y cero hooks globales invasivos.

---

## Modelos del Panel: Upper Notch UI

La interfaz de openDynamic evoluciona mediante una máquina de estados finita (`IslandStateMachine`) y resortes elásticos continuos entre cuatro configuraciones geométricas principales:

<div align="center">
  <img src="./docs/assets/panel-models.svg" alt="Modelos Visuales del Panel Upper Notch de openDynamic: Sensor en Reposo, Compacto, Split Multitasking y Expandido" width="100%" />
</div>

| Estado del Panel | Dimensiones (`DIP`) | Radio Inferior | Comportamiento Principal |
|---|---|:---:|---|
| **Reposo (`Hidden`)** | `80 × 4` *(sensor `120 × 4`)* | `2 DIP` | Opacidad `0.01`; invisible al escritorio, conserva detección de hover para el Reloj Ambiental y rueda para volumen. |
| **Compacto (`Compact`)** | `200 × 36` | `14 DIP` | Muestra la actividad de mayor prioridad con carátula/icono, texto conciso y espectro FFT de 12 bandas o insignia de estado. |
| **Split (`Split`)** | `280 × 36` *(234 + 10 + 36)* | `14 DIP` | Presenta dos actividades simultáneas; clic en la burbuja satélite para intercambiar prioridades. Aloja puntos de privacidad (`52–62 DIP`). |
| **Expandido (`Expanded`)** | `400 × 185` *(adaptable)* | `16 DIP` | Despliega controles interactivos completos (reproductor y espectro de 24 bandas, capturas, tarjetas CPU/RAM, temporizadores) sin robar foco de teclado. |

> **Perfiles de movimiento (`MotionMode`):** Soporta modo `Auto` (sincronizado con la configuración de accesibilidad de Windows vía `WM_SETTINGCHANGE`), `Reduced` (amortiguamiento crítico $\zeta = 1.0$, 0% sobreimpulso y transiciones $\le 150\text{ ms}$ conforme a **WCAG 2.1**) y `Full` (resortes subamortiguados con rebote natural ~4%).

---

## Características Principales

openDynamic integra **13 widgets reactivos** ordenados por un resolvedor determinista de prioridades (`PriorityResolver`):

### Ecosistema de Widgets

| Categoría | Widget | Prioridad | Capacidades Clave |
|---|---|:---:|---|
| **Multimedia** | **Reproductor GSMTC & Espectro** | `30` | Integración `Windows.Media.Control`, carátula congelada en memoria, extrapolación de línea de tiempo, color de acento dinámico en el borde, gestos horizontales y analizador **FFT Cooley-Tukey Radix-2** propio (12/24 bandas, 0 asignaciones por cuadro). |
| **Audio** | **Control de Volumen** | `80` | Control instantáneo mediante `NAudio.Wasapi` (`AudioEndpointVolume`), barra de progreso limpia, indicador de silencio y ajuste directo con la rueda del ratón sobre la muesca. |
| **Energía** | **Batería y Cargador** | `90` | Eventos nativos `WM_POWERBROADCAST` (0% polling), alertas de conexión/desconexión y umbrales configurables de batería baja (`20%`) y crítica (`10%`). |
| **Energía** | **Ahorro de Energía Adaptativo** | `88` | Detección reactiva WNF/WinRT (`PowerManager.EnergySaverStatusChanged`), supresión en arranque/reanudación (`10 s`) y activación automática de `ResourceProfile` eficiente. |
| **Privacidad** | **Sensores de Cámara y Micrófono** | `85` | Vigilancia pasiva del `ConsentStore` (`RegNotifyChangeKeyValue`), alertas transitorias y puntos persistentes en la cápsula satélite (cámara `#34C759` / micrófono `#FF9500`) con lista de exclusiones. |
| **Productividad** | **Vista Previa de Capturas** | `75` | `FileSystemWatcher` sobre `FOLDERID_Screenshots` + carpeta opcional, espera asíncrona de estabilidad (`300 ms`), decodificación sin bloqueo de archivo, historial en RAM (hasta 5), `Drag & Drop` seguro (`Copy`), copiar, revelar en Explorador y Papelera con doble confirmación. |
| **Productividad** | **Portapapeles Reciente (Opt-in)** | `55` | Desactivado por defecto. Captura vía `WM_CLIPBOARDUPDATE` exclusivamente en RAM, excluye gestores de contraseñas (`ClipboardExclusionFormat`) y se purga al bloquear o suspender sesión. |
| **Tiempo** | **Temporizadores y Pomodoro** | `50` / `100` | Hasta **5 temporizadores** simultáneos con preajustes configurables, ciclos Pomodoro, cola de alarmas prioritarias (`100`) y persistencia atómica. |
| **Tiempo** | **Cronómetro de Precisión** | `45` | Medición continua con registro de vueltas (*laps*) en vistas compacta, split y expandida. |
| **Tiempo** | **Reloj Ambiental en Reposo** | `5` | Activación `OnHover` sobre la franja superior (`120 × 4 DIP`), primer tick alineado al segundo `:00.000`, sincronización `WM_TIMECHANGE`, formato 12h/24h, segundos y semana ISO 8601. |
| **Sistema** | **Conectividad de Red** | `65` | Notificaciones reactivas ante cambios en Wi-Fi y Ethernet con antirrebote y supresión tras suspensión. |
| **Sistema** | **Periféricos USB y Bluetooth** | `60` | Detección de conexión/desconexión con clasificación por tipo (audio, teclado, mouse, almacenamiento), nivel de batería Bluetooth cuando aplica y coalescencia de eventos. |
| **Sistema** | **Monitor de Hardware (Opt-in)** | `10` | Tarjetas de telemetría para CPU, RAM y GPU (`GetSystemTimes`, `GlobalMemoryStatusEx` y muestreo PDH asíncrono fuera del hilo de UI). |

<details>
<summary><strong>Profundización técnica: Visualizador FFT, Capturas sin bloqueo, Ahorro de energía y Accesibilidad</strong></summary>

1. **Analizador de Espectro FFT de Cero Asignaciones (`AudioSpectrumService` & `SpectrumAnalyzer`):**
   - Modos configurables: `Disabled`, `Simulated` (ondas procedurales ~30 FPS) y `Real` (`WasapiLoopbackCapture`).
   - Implementación pura en `OpenDynamic.Core` de FFT **Cooley-Tukey Radix-2** iterativa con ventana de Hann y solapamiento del 50%, usando búferes preasignados (`0 B` de presión sobre el GC por cuadro) y suavizado asimétrico (*attack* 0.65 / *decay* 0.85).
   - Política estricta (`VisualizerActivationPolicy`): solo captura cuando hay reproducción activa (`IsMediaPlaying`), el widget es visible, el panel no está oculto y no hay pantalla completa exclusiva; ante errores COM WASAPI degrada limpiamente a `Simulated` y se reconecta al cambiar el dispositivo predeterminado (`IMMNotificationClient`).

2. **Capturas de Pantalla sin Bloqueo (`ScreenshotWatcherService` & `FileStabilityPolicy`):**
   - Resuelve `FOLDERID_Screenshots` mediante `SHGetKnownFolderPath`, valida rutas canónicas y rechaza *reparse points* fuera de las carpetas autorizadas (`ScreenshotFileFilter`).
   - Verifica estabilidad de escritura (`300 ms` sin cambio de tamaño + apertura compartida) antes de decodificar la miniatura en memoria (`DecodePixelWidth = 320`, `BitmapCacheOption.OnLoad`, `Freeze()`), liberando de inmediato el descriptor en disco.
   - Nota de Windows: `Win + PrtScn` guarda directamente en disco; `Win + Shift + S` copia al portapapeles (cubierto por `ClipboardWidget`) salvo que la Herramienta Recortes esté configurada para autoguardado en disco.

3. **Perfil Adaptativo de Recursos (`ResourceProfilePolicy`):**
   - Cuando Windows activa el ahorro de batería, conmuta resortes a amortiguamiento directo (respetando `MotionMode.Full` si el usuario lo fijó), pasa el visualizador a `Simulated` y espacia el muestreo de hardware de `2.0 s` a `5.0 s`. Maneja PCs de escritorio sin batería (`NotSupported`) de forma silenciosa.

4. **Accesibilidad Integral (WCAG 2.1 + Windows 11):**
   - Detección nativa de `SystemParameters.HighContrast` (tema claro y oscuro) aplicando pinceles `SystemColors.*Key`, borde sólido de `1 DIP` y fondo opaco.
   - Soporte completo para el Narrador de Windows (`AutomationProperties.Name`, `HelpText` y `LiveSetting="Polite"`).
   - Interacción sin robo de foco mediante `WS_EX_NOACTIVATE` y `WM_MOUSEACTIVATE`, más *click-through* dinámico por píxel sobre zonas transparentes.

</details>

---

## Instalación

### Requisitos del Sistema

| Componente | Requisito Mínimo |
|---|---|
| **Sistema Operativo** | Windows 10 (versión 2004 / compilación `19041` o superior) o Windows 11 |
| **Arquitectura** | `x64` (64 bits) |
| **Runtime (Usuario Final)** | [Microsoft .NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) |
| **SDK (Desarrolladores)** | [.NET 10 SDK](https://dotnet.microsoft.com/download) |

### Opción 1 · Instalador Oficial de Windows (Recomendado)

1. Descarga `openDynamic-setup.exe` desde la sección de [Releases](https://github.com/DAHL13/openDynamic/releases).
2. Ejecuta el instalador:
   - **Sin permisos de Administrador (`UAC lowest`):** Se instala de forma aislada en `%LocalAppData%\Programs\openDynamic`.
   - Detecta automáticamente si falta **.NET 10 Desktop Runtime** y ofrece su descarga directa.
   - Permite configurar inicio automático con Windows (`HKCU\...\Run`) y accesos directos.
3. Al desinstalar, limpia el registro de autostart y consulta si deseas conservar o eliminar tus preferencias en `%AppData%\openDynamic\settings.json`.

### Opción 2 · Paquete Portátil (`.ZIP`)

1. Descarga `openDynamic-portable-win-x64.zip` desde [Releases](https://github.com/DAHL13/openDynamic/releases).
2. Descomprime el contenido en la carpeta de tu preferencia.
3. Ejecuta `OpenDynamic.App.exe` directamente (sin instalación previa).

<details>
<summary><strong>Verificación de integridad criptográfica (SHA-256) y aviso de Windows SmartScreen</strong></summary>

- **Verificar hashes SHA-256:** Compara los binarios descargados contra el archivo oficial [`SHA256SUMS.txt`](./SHA256SUMS.txt) incluido en cada lanzamiento:
  ```powershell
  Get-FileHash -Path openDynamic-setup.exe -Algorithm SHA256
  Get-FileHash -Path openDynamic-portable-win-x64.zip -Algorithm SHA256
  ```
- **Windows SmartScreen:** Al ser un proyecto independiente de código abierto sin certificado comercial de firma EV, Windows Defender SmartScreen puede mostrar una advertencia preventiva la primera vez que ejecutes el binario. Tras verificar que el hash SHA-256 coincide con el publicado en el release oficial, puedes pulsar **Más información → Ejecutar de todas formas**.

</details>

---

## Atajos de Teclado e Interacción

| Acción | Control / Atajo | Descripción |
|---|---|---|
| **Mostrar / Ocultar Notch** | `Win + Ctrl + I` | Atajo global configurable registrado nativamente con Win32 `RegisterHotKey`. |
| **Control Rápido de Volumen** | **Rueda del ratón** sobre el Notch | Sube o baja el volumen maestro directamente al girar la rueda sobre la muesca. |
| **Pista Anterior / Siguiente (Rueda)** | **Rueda inclinable / Touchpad horizontal** (`WM_MOUSEHWHEEL`) | Cambio de pista sobre la cápsula multimedia con *cooldown* de `400 ms` para evitar saltos dobles. |
| **Pista Anterior / Siguiente (Gesto)** | **Arrastre horizontal** en cabecera expandida | Deslizamiento suave con amortiguación y retorno elástico visual. |
| **Expandir Actividad** | **Clic izquierdo** o **Hover** (`> 250 ms`) | Despliega la tarjeta interactiva completa sin quitar el foco de la ventana activa. |
| **Colapsar Actividad** | **Clic fuera** o **Hover leave** (`> 350 ms`) | Regresa fluidamente a estado `Compact` o `Split` mediante resortes. |
| **Intercambiar en Modo Split** | **Clic en la burbuja satélite** | Alterna al instante la actividad principal y la secundaria. |
| **Menú y Ajustes en Vivo** | **Clic derecho en el icono del Tray** | Abre la ventana de Ajustes (MVVM), alterna monitor de hardware/portapapeles, reinicia posición o cierra limpiamente. |

---

## Rendimiento y Privacidad

### Mediciones Reales Auditadas (`Release v2.0.1`)

Medidas obtenidas sobre el binario compilado en `Release` (`win-x64`, .NET 10, Windows 11, Ryzen 7 5700G — ver [`scripts/resultados-rendimiento-v2-v2.0.1.json`](./scripts/resultados-rendimiento-v2-v2.0.1.json)) tras retirar la recolección forzada de memoria en el hilo UI (**ADR-032**):

| Métrica | Presupuesto Técnico | Medición Real (`v2.0.1`) | Estado |
|---|---|---|:---:|
| **CPU en Reposo (5 min, estado `Hidden`)** | `< 0.5%` *(ideal `0.0%`)* | **`0.00%`** *(0 temporizadores activos)* | ✔ Cumplido |
| **Memoria Privada en Reposo / Arranque** | `< 80 MB` | **`37.05–37.77 MB`** reposo · **`~45.3 MB`** activo *(WS compartido D3D/WPF ~112–127 MB)* | ✔ Superado |
| **CPU durante Animación de Resorte** | `< 5.0%` | **`< 1.0%`** pico transitorio *(60–144 FPS sin microtirones)* | ✔ Cumplido |
| **Espectro FFT Real (CPU / GC)** | `< 2.0%` CPU · `0 B` alloc | **`~0.004% – 1.0%` CPU** · **`0 B / frame`** *(0% en pausa)* | ✔ Cumplido |
| **Suscripción `CompositionTarget.Rendering`** | Desuscrito al asentarse | **`0` suscripciones activas** en reposo | ✔ Cumplido |
| **Conexiones de Red (`TCP` / `UDP`)** | `0` salientes | **`0` TCP / `0` UDP** | ✔ Verificado |
| **Compilación y Pruebas Unitarias** | `0` advertencias | **`0` advertencias · `657 / 657` pruebas en verde** | ✔ Auditado |

### Declaración de Privacidad y Seguridad

- **Sin Telemetría ni Red:** openDynamic no envía analíticas ni realiza conexiones de red; el widget de red consulta únicamente interfaces locales del sistema operativo.
- **Sin Hooks Globales:** No utiliza `WH_KEYBOARD_LL` ni `WH_MOUSE_LL`.
- **Datos Sensibles Solo en RAM:** El portapapeles reciente (opt-in) y el búfer PCM del espectro de audio se procesan únicamente en memoria volátil y jamás se escriben en disco.
- **Logs Auditados (`Serilog`):** Nivel `Information` en `Release` bajo `%LocalAppData%\openDynamic\logs`, con redacción automática de rutas de usuario, nombres de archivo, títulos multimedia, SSIDs Wi-Fi, periféricos y etiquetas de temporizador.

---

## Arquitectura y Documentación

La solución separa estrictamente el motor matemático y de dominio puro (`OpenDynamic.Core`, `net10.0`, cero dependencias de Windows) de la capa de presentación nativa (`OpenDynamic.App`, WPF `PerMonitorV2` + adaptadores Win32/WinRT/WASAPI).

### Recursos de Documentación

| Documento | Descripción |
|---|---|
| [**Arquitectura y Guía de Widgets (`docs/arquitectura.md`)**](./docs/arquitectura.md) | Diagramas Mermaid de capas, flujo de `IslandOrchestrator`, FSM y guía de 10 pasos para crear nuevos widgets. |
| [**Notas de Lanzamiento v2.0.1 (`docs/release-notes-2.0.1.md`)**](./docs/release-notes-2.0.1.md) | Detalle de ADR-032, fijación de dependencias CI por SHA, contención asíncrona y consolidación de auditoría. |
| [**Notas de Lanzamiento v2.0.0 (`docs/release-notes-2.0.0.md`)**](./docs/release-notes-2.0.0.md) | Resumen ejecutivo del lanzamiento mayor v2.0.0 y guía de actualización desde v1.0.0. |
| [**Registro de Decisiones (`DECISIONS.md`)**](./DECISIONS.md) | Histórico técnico completo desde ADR-001 hasta ADR-032. |
| **Auditoría Integral** | Verificación de seguridad, concurrencia, ciclo de vida, accesibilidad y rendimiento en [`docs/auditoria-v2.0.0.md`](./docs/auditoria-v2.0.0.md) y [`AUDITORIA.md`](./AUDITORIA.md). |
| [**Matriz de Pruebas (`docs/pruebas.md`)**](./docs/pruebas.md) | Cobertura unitaria determinista y protocolo de pruebas manuales `[MANUAL]`. |
| [**Gobernanza OSS**](./CONTRIBUTING.md) | [`CONTRIBUTING.md`](./CONTRIBUTING.md), [`SECURITY.md`](./SECURITY.md), [`CHANGELOG.md`](./CHANGELOG.md) y [`THIRD-PARTY-NOTICES.md`](./THIRD-PARTY-NOTICES.md). |

### Stack Tecnológico

| Capa | Tecnologías |
|---|---|
| **Núcleo & Lenguaje** | C# 13+ (`LangVersion latest`), .NET 10 (`net10.0` / `net10.0-windows10.0.19041.0`) |
| **Interfaz & Patrón** | WPF (`PerMonitorV2`, UI Automation), `CommunityToolkit.Mvvm` (`8.4.2`) |
| **Inyección de Dependencias** | `Microsoft.Extensions.DependencyInjection` (`10.0.12`) |
| **Audio & Multimedia** | `NAudio.Wasapi` (`2.3.0`), FFT Cooley-Tukey Radix-2 en Core, WinRT `Windows.Media.Control` |
| **Integración Windows** | `H.NotifyIcon.Wpf` (`2.4.1`), Win32 `RegisterHotKey` / `WM_POWERBROADCAST` / `SHFileOperationW` |
| **Persistencia & Logs** | `System.Text.Json` (esquema v14 atómico con `.bak`), `Serilog` (`4.4.0`) + `Serilog.Sinks.File` (`7.0.0`) |
| **Calidad & Empaquetado** | `xUnit` (`2.9.3`, 657 pruebas), `TreatWarningsAsErrors`, Inno Setup 6 (ReadyToRun) |

---

## Compilación y Desarrollo

```powershell
# 1. Restaurar dependencias
dotnet restore openDynamic.sln

# 2. Verificar formato (.editorconfig)
dotnet format openDynamic.sln --verify-no-changes --no-restore

# 3. Compilar en modo Release (0 advertencias permitidas)
dotnet build openDynamic.sln -c Release --no-restore

# 4. Ejecutar las 657 pruebas unitarias
dotnet test openDynamic.sln -c Release --no-build

# 5. Ejecutar verificación rápida de arranque y cierre limpio (smoke test)
dotnet run --project src/OpenDynamic.App/OpenDynamic.App.csproj -c Release -- --smoke-test

# 6. Publicar paquete ReadyToRun (win-x64)
dotnet publish src/OpenDynamic.App/OpenDynamic.App.csproj -c Release -r win-x64 -p:PublishReadyToRun=true --self-contained false -o publish
```

---

## Contribución, Autoría y Licencia

Las contribuciones son bienvenidas; consulta previamente [`CONTRIBUTING.md`](./CONTRIBUTING.md) para conocer las Reglas de Oro de rendimiento, pruebas y formato de commits.

- **Autor y Desarrollador Principal:** [@DAHL13](https://github.com/DAHL13)
- **Asistencia de Inteligencia Artificial:** El diseño arquitectónico, implementación y aseguramiento de calidad (QA) de openDynamic contaron con asistencia técnica de Inteligencia Artificial.
- **Licencia:** Distribuido bajo la **[Licencia MIT](./LICENSE)**. Consulta [`THIRD-PARTY-NOTICES.md`](./THIRD-PARTY-NOTICES.md) para las atribuciones de dependencias de terceros.
