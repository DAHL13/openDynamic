using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Serilog;

namespace OpenDynamic.App.Infrastructure;

/// <summary>
/// Manages system high contrast detection and dynamic color themes (Task 5).
/// When high contrast is active, switches brushes to native SystemColors and ensures a 1 DIP border.
/// </summary>
public static class AccessibilityThemeManager
{
    private static bool _initialized;

    public static bool IsHighContrast { get; private set; }

    public static event EventHandler<bool>? ThemeChanged;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        ApplyTheme(SystemParameters.HighContrast);
        SystemParameters.StaticPropertyChanged += OnStaticPropertyChanged;
    }

    public static void Shutdown()
    {
        if (!_initialized) return;
        SystemParameters.StaticPropertyChanged -= OnStaticPropertyChanged;
        _initialized = false;
    }

    private static void OnStaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            Log.Information("AccessibilityThemeManager: System high contrast property changed to {HighContrast}.", SystemParameters.HighContrast);
            ApplyTheme(SystemParameters.HighContrast);
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static void ApplyTheme(bool isHighContrast)
    {
        IsHighContrast = isHighContrast;
        var resources = Application.Current?.Resources;
        if (resources == null) return;

        if (isHighContrast)
        {
            // High contrast: map to dynamic system colors with 1 DIP border so both light and dark HC themes stay legible
            resources["AppCapsuleBackgroundBrush"] = SystemColors.WindowBrush;
            resources["AppBorderBrush"] = SystemColors.WindowTextBrush;
            resources["AppNotchBorderThickness"] = new Thickness(1);
            resources["AppTextPrimaryBrush"] = SystemColors.WindowTextBrush;
            resources["AppTextSecondaryBrush"] = SystemColors.WindowTextBrush;
            resources["AppTextMutedBrush"] = SystemColors.WindowTextBrush;
            resources["AppControlBackgroundBrush"] = SystemColors.ControlBrush;
            resources["AppControlTextBrush"] = SystemColors.ControlTextBrush;
            resources["AppSubtleSurfaceBrush"] = SystemColors.ControlBrush;
            resources["AppSubtleListBrush"] = SystemColors.WindowBrush;
            resources["AppSubtleSegmentBrush"] = SystemColors.ControlBrush;
            resources["AppSubtleTrackBrush"] = SystemColors.ControlDarkBrush;
            resources["AppAccentBrush"] = SystemColors.HighlightBrush;
            resources["AppAccentTextBrush"] = SystemColors.HighlightTextBrush;

            resources["AppSettingsWindowBackgroundBrush"] = SystemColors.WindowBrush;
            resources["AppSettingsHeaderBackgroundBrush"] = SystemColors.WindowBrush;
            resources["AppSettingsHeaderBorderBrush"] = SystemColors.WindowTextBrush;
            resources["AppSettingsCardBackgroundBrush"] = SystemColors.ControlBrush;
            resources["AppSettingsCardBorderBrush"] = SystemColors.WindowTextBrush;
            resources["AppSettingsInputBackgroundBrush"] = SystemColors.WindowBrush;
            resources["AppSettingsInputBorderBrush"] = SystemColors.WindowTextBrush;
            resources["AppSettingsButtonBackgroundBrush"] = SystemColors.ControlBrush;
            resources["AppSettingsTextPrimaryBrush"] = SystemColors.WindowTextBrush;
            resources["AppSettingsTextSecondaryBrush"] = SystemColors.WindowTextBrush;
            resources["AppSettingsTextMutedBrush"] = SystemColors.WindowTextBrush;
            resources["AppSettingsAccentBrush"] = SystemColors.WindowTextBrush;
            resources["AppSettingsBadgeBrush"] = SystemColors.WindowTextBrush;
        }
        else
        {
            // Standard dark theme: ensure crisp, permanent 1 DIP perimeter border (#55FFFFFF) and neutral white accent
            resources["AppCapsuleBackgroundBrush"] = CreateFrozenBrush(Colors.Black);
            resources["AppBorderBrush"] = CreateFrozenBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
            resources["AppNotchBorderThickness"] = new Thickness(1, 0, 1, 1);
            resources["AppTextPrimaryBrush"] = CreateFrozenBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
            resources["AppTextSecondaryBrush"] = CreateFrozenBrush(Color.FromRgb(0xAA, 0xAA, 0xAA));
            resources["AppTextMutedBrush"] = CreateFrozenBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
            resources["AppControlBackgroundBrush"] = CreateFrozenBrush(Color.FromRgb(0x2C, 0x2C, 0x2E));
            resources["AppControlTextBrush"] = CreateFrozenBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
            resources["AppSubtleSurfaceBrush"] = CreateFrozenBrush(Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF));
            resources["AppSubtleListBrush"] = CreateFrozenBrush(Color.FromRgb(0x14, 0x14, 0x16));
            resources["AppSubtleSegmentBrush"] = CreateFrozenBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
            resources["AppSubtleTrackBrush"] = CreateFrozenBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
            resources["AppAccentBrush"] = CreateFrozenBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
            resources["AppAccentTextBrush"] = CreateFrozenBrush(Colors.Black);

            resources["AppSettingsWindowBackgroundBrush"] = CreateFrozenBrush(Color.FromRgb(0x13, 0x14, 0x18));
            resources["AppSettingsHeaderBackgroundBrush"] = CreateFrozenBrush(Color.FromRgb(0x18, 0x19, 0x20));
            resources["AppSettingsHeaderBorderBrush"] = CreateFrozenBrush(Color.FromRgb(0x25, 0x27, 0x30));
            resources["AppSettingsCardBackgroundBrush"] = CreateFrozenBrush(Color.FromRgb(0x1C, 0x1E, 0x24));
            resources["AppSettingsCardBorderBrush"] = CreateFrozenBrush(Color.FromRgb(0x2A, 0x2D, 0x36));
            resources["AppSettingsInputBackgroundBrush"] = CreateFrozenBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
            resources["AppSettingsInputBorderBrush"] = CreateFrozenBrush(Color.FromRgb(0x3B, 0x42, 0x52));
            resources["AppSettingsButtonBackgroundBrush"] = CreateFrozenBrush(Color.FromRgb(0x25, 0x2A, 0x36));
            resources["AppSettingsTextPrimaryBrush"] = CreateFrozenBrush(Color.FromRgb(0xF0, 0xF2, 0xF5));
            resources["AppSettingsTextSecondaryBrush"] = CreateFrozenBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
            resources["AppSettingsTextMutedBrush"] = CreateFrozenBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
            resources["AppSettingsAccentBrush"] = CreateFrozenBrush(Color.FromRgb(0x60, 0xA5, 0xFA));
            resources["AppSettingsBadgeBrush"] = CreateFrozenBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
        }

        ThemeChanged?.Invoke(null, isHighContrast);
        Log.Information("AccessibilityThemeManager: Theme applied (HighContrast={IsHighContrast})", isHighContrast);
    }
}
