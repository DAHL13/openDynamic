# Arquitectura Técnica de openDynamic (v2.0.0)

> **openDynamic** es una implementación de Dynamic Island / Upper Notch superior para Windows 10/11 construida sobre .NET 10 y WPF, diseñada con enfoque de alto rendimiento, animaciones fluidas basadas en física de resortes y consumo mínimo de recursos (`PrivateMemorySize64` ~42 MB < 80 MB, 0.00% CPU y 0 timers activos en reposo).

---

## 1. Diagrama Conceptual de Capas (Core vs. App)

La arquitectura de openDynamic sigue un principio estricto de separación entre el motor lógico-matemático agnóstico del sistema operativo (`OpenDynamic.Core`) y el host nativo de Windows / WPF (`OpenDynamic.App`).

```mermaid
graph TD
    subgraph OpenDynamic_App["OpenDynamic.App (net10.0-windows10.0.19041.0)"]
        subgraph UI["Capa de Presentación (WPF Upper Notch UI)"]
            IW[IslandWindow - Overlay Topmost PerMonitorV2]
            IV[IslandView - Host de Vistas y Clips Geométricos]
            SW[SettingsWindow & SettingsViewModel]
            Anim[IslandAnimator - CompositionTarget.Rendering Loop]
        end

        subgraph Orchestration["Orquestación de Actividades"]
            Orch[IslandOrchestrator]
        end

        subgraph WidgetsApp["13 Widgets Reactivos del Sistema"]
            MW[MediaWidget]
            VW[VolumeWidget]
            BW[BatteryWidget]
            ESW[EnergySaverWidget]
            PW[PrivacyWidget]
            SSW[ScreenshotWidget]
            NW[NetworkWidget]
            DW[DeviceWidget]
            CW[ClipboardWidget]
            TW[TimerWidget]
            STW[StopwatchWidget]
            HW[HardwareWidget]
            ACW[AmbientClockWidget]
        end

        subgraph Services["Servicios de Plataforma (Win32 / WinRT / WASAPI / WNF)"]
            MS[MediaService & AudioSpectrumService]
            VS[VolumeService - NAudio.Wasapi]
            PS[PowerService & EnergySaverService - WNF/Win32]
            PAM[PrivacyAccessMonitor - RegNotifyChangeKeyValue]
            SWS[ScreenshotWatcherService - FileSystemWatcher]
            NS[NetworkService & DeviceService]
            CS[ClipboardService - WM_CLIPBOARDUPDATE]
            HS[HardwareService - Async PDH / Win32]
            HKS[HotkeyService]
            FSW[FullscreenWatcher]
            AS[AutostartService - Registry HKCU]
        end

        subgraph Infra["Infraestructura"]
            DI[Dependency Injection]
            SI[SingleInstance Mutex + EventWaitHandle]
            Tray[TrayIconManager - H.NotifyIcon.Wpf]
            Log[Serilog Rolling File - PII Redacted]
        end
    end

    subgraph OpenDynamic_Core["OpenDynamic.Core (net10.0 - 100% Puro / Agnóstico de SO)"]
        FSM[IslandStateMachine & IslandState]
        Layout[IslandLayout & CapsuleDimensions]
        Physics[Spring Physics Engine & MotionProfile]
        Resolver[PriorityResolver & ActivityActivationMode]
        FFT[FftProcessor Cooley-Tukey Radix-2 & Spectrum]
        Policies[Alert Policies & ResourceProfilePolicy]
        Timing[TimerCollection, TimerController & StopwatchController]
        PosCalc[IslandPositionCalculator]
        SettingsCore[AppSettings & SettingsService - Schema v14]
    end

    %% Relaciones
    IW --> IV
    IW --> Anim
    IV --> Orch
    Anim --> FSM
    Anim --> Physics
    Orch --> Resolver
    Orch --> FSM
    Orch --> Layout
    WidgetsApp --> Orch
    WidgetsApp --> Services
    IW --> PosCalc
    IW --> FSW
    SW --> SettingsCore
    Orch --> SettingsCore
```

### Características de las Capas:

1. **`OpenDynamic.Core` (net10.0):**
   - **Cero dependencias de Windows:** No referencia WPF, Win32, WinRT ni COM. Compila y ejecuta en cualquier entorno .NET 10.
   - **Motor de física (`Spring.cs`):** Resuelve ecuaciones diferenciales de segundo orden con amortiguación crítica o elástica mediante integración numérica por sub-stepping.
   - **Máquina de Estados (`IslandStateMachine.cs`):** Valida y gestiona las transiciones entre estados válidos (`Hidden`, `Compact`, `Expanded`, `Split`).
   - **Resolvedor de Prioridades (`PriorityResolver.cs`):** Algoritmo determinista que ordena actividades en competencia.
   - **Persistencia (`SettingsService.cs`):** Serialización atómica JSON con control de versiones de esquema y migraciones automáticas.

2. **`OpenDynamic.App` (net10.0-windows10.0.19041.0):**
   - **Ventana Overlay (`IslandWindow.xaml`):** Ventana sin marco (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED`), con click-through selectivo por píxel en áreas transparentes (`WS_EX_TRANSPARENT` dinámico) y soporte PerMonitorV2.
   - **Loop de renderizado reactivo (`IslandAnimator.cs`):** Se suscribe a `CompositionTarget.Rendering` exclusivamente durante el movimiento de los resortes; se desuscribe de inmediato al asentarse la animación para garantizar 0.0% CPU en reposo.
   - **Servicios reactivos:** Sin hilos en bucles infinitos (`while(true)`) ni hooks globales de bajo nivel (`WH_MOUSE_LL`, `WH_KEYBOARD_LL`).

---

## 2. Flujo del IslandOrchestrator

El `IslandOrchestrator` es el componente central de coordinación. Es el único componente con autoridad para solicitar cambios de estado a la máquina de estados y decidir qué widget se muestra en la cápsula principal y cuál en la burbuja satélite (Split).

```mermaid
sequenceDiagram
    autonumber
    participant W as Widget (IActivitySource)
    participant O as IslandOrchestrator
    participant PR as PriorityResolver
    participant FSM as IslandStateMachine
    participant A as IslandAnimator
    participant V as IslandView

    W->>O: ActivityChanged (New Activity / Status Updated)
    O->>PR: ResolveActivities(activeSources)
    PR-->>O: (PrimaryActivity, SecondaryActivity?)

    alt No hay actividades activas
        O->>FSM: RequestTransition(Hidden)
    else Una sola actividad
        O->>FSM: RequestTransition(Compact)
    else Dos o más actividades concurrentes
        O->>FSM: RequestTransition(Split)
    end

    FSM->>A: ApplyState(TargetState, Dimensions)
    A->>V: Actualizar Vistas y Resortes (Spring Animation)
    
    opt Usuario pasa cursor sobre el Notch (Hover)
        V->>O: HoverEnter (250ms delay)
        O->>FSM: RequestTransition(Expanded)
        FSM->>A: Expandir (400x185 DIP base o tamaño específico del widget)
    end

    opt Usuario retira cursor (Hover Leave)
        V->>O: HoverLeave (350ms delay)
        O->>FSM: RequestTransition(Compact o Split)
        FSM->>A: Colapsar a tamaño base
    end
```

### Tabla de Prioridades de Actividades (`ActivityPriority`):

| Prioridad (`ActivityPriority`) | Widget | Tipo de Actividad | Comportamiento |
|---|---|---|---|
| **500** (`Critical`) / **200** (`TransientNotice`) | Reservado | Avisos críticos del sistema | Niveles reservados en `ActivityPriority` para notificaciones críticas. |
| **100** (`TimerAlert`) | `TimerWidget` | Alarma de temporizador expirado | Sube de `50` a `100` al finalizar la cuenta regresiva; muestra alarma visual hasta descartar/reiniciar. |
| **90** (`Battery`) | `BatteryWidget` | Batería baja/crítica o cambio de cargador | Transitorio (5 s al cambiar estado o umbral de batería). |
| **88** (`EnergySaver`) | `EnergySaverWidget` | Activación de Ahorro de Energía | Transitorio al conmutar el perfil de ahorro de energía Windows. |
| **85** (`Privacy`) | `PrivacyWidget` | Acceso activo a Micrófono / Cámara | Alerta ante acceso de procesos a micrófono/cámara (con lista de exclusión). |
| **80** (`Volume`) | `VolumeWidget` | Control de Volumen WASAPI | Transitorio (2.5 s tras cambio de volumen por rueda o teclas multimedia). |
| **75** (`Screenshot`) | `ScreenshotWidget` | Nueva captura detectada | Transitorio con previsualización, copiar, revelar en Explorador y arrastre de archivo. |
| **65** (`Network`) | `NetworkWidget` | Cambios de conectividad Wi‑Fi/Ethernet | Transitorio con debounce y supresión tras reanudación de suspensión. |
| **60** (`Device`) | `DeviceWidget` | Conexión/desconexión Bluetooth o USB | Transitorio con coalescencia de eventos y nivel de batería BT cuando aplica. |
| **55** (`Clipboard`) | `ClipboardWidget` | Historial reciente de Portapapeles | Transitorio / expandible para texto, imágenes y archivos copiados. |
| **50** (`Timer`) | `TimerWidget` | Temporizador en cuenta regresiva | Continuo mientras corre el temporizador en compacto/split/expandido. |
| **45** (`Stopwatch`) | `StopwatchWidget` | Cronómetro | Continuo mientras el cronómetro está activo o pausado visible. |
| **30** (`Media`) | `MediaWidget` | Reproducción Multimedia (GSMTC) + WASAPI | Continuo mientras hay reproducción activa; ofrece controles, carátula, color dinámico y espectro. |
| **10** (`Hardware`) | `HardwareWidget` | Monitor de CPU / RAM / GPU | Continuo opt-in si el usuario habilita la monitorización en Ajustes. |
| **5** (`AmbientClock`) | `AmbientClockWidget` | Reloj Ambiental / Fecha | Opcional de mínima prioridad cuando no hay otra actividad activa. |

*(En compilaciones `DEBUG`, `DemoWidgetA` (prioridad 70) y `DemoWidgetB` (prioridad 50) están disponibles exclusivamente en `IslandDebugWindow`.)*

---

## 3. Ciclo de Vida de los Estados (FSM)

La máquina de estados finita (`IslandStateMachine`) controla de forma determinista la forma, el tamaño y la interactividad del notch superior:

```mermaid
stateDiagram-v2
    [*] --> Hidden

    Hidden --> Compact : Nueva Actividad / Hover en Bisel (80x4 DIP)
    Compact --> Hidden : Actividad Finalizada / Pantalla Completa Activa

    Compact --> Expanded : Click / Hover Sostenido (>250ms)
    Expanded --> Compact : Click Fuera / Hover Leave (>350ms) / Timeout Transitorio

    Compact --> Split : Se Activa 2ª Actividad Concurrente
    Split --> Compact : 1 de las 2 Actividades Finaliza
    Split --> Hidden : Todas las Actividades Finalizan / Pantalla Completa

    Split --> Expanded : Click o Hover en Isla Principal o Satélite
    Expanded --> Split : Hover Leave si coexisten 2 Actividades

    note right of Hidden
        80x4 DIP, Opacidad 0.01
        Pegado al marco superior.
        Sensor invisible de hover y rueda.
    end note

    note right of Compact
        200x36 DIP, Opacidad 1.0
        Esquinas inf.: 14 DIP
        Borde superior plano (0 DIP).
    end note

    note right of Split
        Principal: 234x36 DIP
        Satélite: 36x36 DIP (Sep: 10 DIP)
        Envergadura total: 280 DIP.
    end note

    note right of Expanded
        400x185 DIP (por defecto), Opacidad 1.0
        Esquinas inf.: 16 DIP
        Controles interactivos completos.
    end note
```

---

## 4. Guía de 10 Pasos para Crear e Integrar un Nuevo Widget

Esta guía describe el procedimiento exacto y paso a paso para que cualquier desarrollador externo implemente un nuevo widget (por ejemplo, `WeatherWidget`) e integrarlo en openDynamic sin modificar el núcleo de animación.

### Paso 1: Definir el Alcance y el Tipo de Actividad
Determina el propósito del widget, si su actividad es continua o transitoria, y su constante de prioridad en `ActivityPriority`.
- **Ejemplo:** Widget de Clima (`WeatherWidget`). Muestra temperatura y condición en modo compacto, pronóstico extendido en modo expandido. Prioridad informativa baja (p. ej. `ActivityPriority.Low` = 10).

### Paso 2: Crear el Modelo de Estado del Widget
Crea la clase inmutable de estado que encapsula los datos a presentar en `src/OpenDynamic.App/Widgets/Weather/Models/WeatherState.cs`:

```csharp
namespace OpenDynamic.App.Widgets.Weather.Models;

public record WeatherState(
    double TemperatureCelsius,
    string ConditionText,
    string WeatherIconKey,
    string CityName,
    double HumidityPercent,
    double WindSpeedKmH
);
```

### Paso 3: Crear el Servicio de Datos en Segundo Plano
Implementa el servicio que consulta la información de manera asíncrona y con consumo de red inteligente en `Services/WeatherService.cs`:

```csharp
namespace OpenDynamic.App.Widgets.Weather.Services;

public interface IWeatherService
{
    WeatherState? CurrentWeather { get; }
    event EventHandler? WeatherUpdated;
}

public class WeatherService : IWeatherService, IDisposable
{
    private readonly PeriodicTimer _timer = new(TimeSpan.FromMinutes(15));
    public WeatherState? CurrentWeather { get; private set; }
    public event EventHandler? WeatherUpdated;

    public WeatherService()
    {
        _ = RefreshLoopAsync();
    }

    private async Task RefreshLoopAsync()
    {
        while (await _timer.WaitForNextTickAsync())
        {
            // Consultar datos de clima sin bloquear la UI
            CurrentWeather = new WeatherState(21.5, "Soleado", "SunIcon", "Madrid", 45, 12);
            WeatherUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose() => _timer.Dispose();
}
```

### Paso 4: Implementar la Clase del Widget (`IslandWidgetBase` / `IIslandWidget`)
Crea `WeatherWidget.cs` heredando de `IslandWidgetBase` para heredar las notificaciones reactivas (`Changed` y `WeakReferenceMessenger`), el ciclo de temporizadores transitorios y las fábricas de vistas:

```csharp
using System.Windows.Controls;
using OpenDynamic.App.Widgets;
using OpenDynamic.App.Widgets.Weather.Models;
using OpenDynamic.App.Widgets.Weather.Services;
using OpenDynamic.App.Widgets.Weather.Views;
using OpenDynamic.Core.Widgets;

namespace OpenDynamic.App.Widgets.Weather;

public sealed class WeatherWidget : IslandWidgetBase, IDisposable
{
    private readonly IWeatherService _weatherService;
    private WeatherState? _state;

    public override string Id => "weather";
    public WeatherState? CurrentWeather => _state;

    public WeatherWidget(IWeatherService weatherService)
        : base(ActivityPriority.Low)
    {
        _weatherService = weatherService;
        _weatherService.WeatherUpdated += OnWeatherUpdated;
    }

    private void OnWeatherUpdated(object? sender, EventArgs e)
    {
        _state = _weatherService.CurrentWeather;
        if (_state != null)
        {
            CurrentActivity = new IslandActivity(Id, _state.ConditionText, Priority);
            Activate();
        }
        else
        {
            Deactivate();
        }
    }

    public override UserControl? CreateCompactView() => new WeatherCompactView { DataContext = this };
    public override UserControl? CreateExpandedView() => new WeatherExpandedView { DataContext = this };

    public override void Dispose()
    {
        _weatherService.WeatherUpdated -= OnWeatherUpdated;
        base.Dispose();
    }
}
```

### Paso 5: Notificar Actividad al `IslandOrchestrator`
Usa `Activate(...)` / `Deactivate()` (y `CurrentActivity`) heredados de `IslandWidgetBase` cuando haya o deje de haber contenido. El `IslandOrchestrator` escucha `Changed` automáticamente tras registrar el widget.

### Paso 6: Diseñar la Vista Compacta en XAML (`WeatherCompactView.xaml`)
Crea `Widgets/Weather/Views/WeatherCompactView.xaml` con controles ligeros pensados para una altura de 36 DIP:

```xml
<UserControl x:Class="OpenDynamic.App.Widgets.Weather.Views.WeatherCompactView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel Orientation="Horizontal" VerticalAlignment="Center" Margin="10,0">
        <!-- Icono Clima -->
        <Path Data="M12,2A10,10 0 1,0 22,12A10,10 0 0,0 12,2Z" Fill="#F59E0B" Width="14" Height="14" Stretch="Uniform"/>
        <!-- Temperatura -->
        <TextBlock Text="{Binding TemperatureCelsius, StringFormat='{}{0:F0}°C'}" 
                   Foreground="White" FontWeight="SemiBold" FontSize="12" Margin="6,0,0,0"/>
    </StackPanel>
</UserControl>
```

### Paso 7: Diseñar la Vista Expandida en XAML (`WeatherExpandedView.xaml`)
Crea `Widgets/Weather/Views/WeatherExpandedView.xaml` para el modo expandido (p. ej. 400x185 DIP):

```xml
<UserControl x:Class="OpenDynamic.App.Widgets.Weather.Views.WeatherExpandedView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Grid Margin="20">
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="Auto"/>
            <ColumnDefinition Width="*"/>
        </Grid.ColumnDefinitions>
        
        <StackPanel Grid.Column="0" VerticalAlignment="Center">
            <TextBlock Text="{Binding CityName}" Foreground="#94A3B8" FontSize="13"/>
            <TextBlock Text="{Binding TemperatureCelsius, StringFormat='{}{0:F1}°C'}" 
                       Foreground="White" FontSize="32" FontWeight="Bold"/>
            <TextBlock Text="{Binding ConditionText}" Foreground="#38BDF8" FontSize="14"/>
        </StackPanel>

        <StackPanel Grid.Column="1" HorizontalAlignment="Right" VerticalAlignment="Center">
            <TextBlock Text="{Binding HumidityPercent, StringFormat='Humedad: {0}%'}" Foreground="#E2E8F0" FontSize="12"/>
            <TextBlock Text="{Binding WindSpeedKmH, StringFormat='Viento: {0} km/h'}" Foreground="#E2E8F0" FontSize="12" Margin="0,4,0,0"/>
        </StackPanel>
    </Grid>
</UserControl>
```

### Paso 8: Exponer los `DataContext` y Dimensiones en el Widget y `IslandView`
Devuelve instancias de `WeatherCompactView` y `WeatherExpandedView` en `CreateCompactView()` / `CreateExpandedView()` con su `DataContext` asignado (si el widget requiere tamaño expandido personalizado, indícalo en `IslandView` al resolver dimensiones del widget activo).

### Paso 9: Registrar el Servicio y Widget en `App.xaml.cs`
En `App.xaml.cs`, registra e inicializa las dependencias:

```csharp
// Registro en ConfigureServices
services.AddSingleton<IWeatherService, WeatherService>();
services.AddSingleton<WeatherWidget>();

// Al inicializar el IslandOrchestrator en OnStartup:
var orchestrator = serviceProvider.GetRequiredService<IslandOrchestrator>();
var weatherWidget = serviceProvider.GetRequiredService<WeatherWidget>();
orchestrator.RegisterWidget(weatherWidget);
weatherWidget.Initialize();
```

### Paso 10: Escribir Pruebas Unitarias en `OpenDynamic.Tests`
En el proyecto de pruebas `tests/OpenDynamic.Tests/`, valida la lógica pura de dominio extraída en `OpenDynamic.Core` sin depender de WPF ni tipos de UI.

---

## 5. Garantías de Rendimiento y Reglas de Oro

1. **CPU 0.0% en Reposo:**
   - La aplicación nunca usa timers en bucle para refrescar la UI visual si no hay cambios.
   - `IslandAnimator` se conecta a `CompositionTarget.Rendering` únicamente mientras `_spring.IsSettled == false`.
2. **Cero Hooks Globales de Bajo Nivel:**
   - Los atajos se registran con `RegisterHotKey` Win32 vinculado al `WndProc`.
   - La rueda del ratón y el hover se capturan por eventos normales de WPF sobre la geometría activa del notch.
3. **Cero Privilegios UAC:**
   - La aplicación corre en espacio de usuario estándar. Las configuraciones residen en `%AppData%\openDynamic\settings.json` y el inicio automático en `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
4. **Click-Through por Píxel:**
   - La ventana overlay tiene tamaño 640x240 DIP con fondo transparente. Los clics sobre áreas transparentes atraviesan inmediatamente a las ventanas que estén detrás gracias a la conmutación dinámica de estilos extendidos Win32.
