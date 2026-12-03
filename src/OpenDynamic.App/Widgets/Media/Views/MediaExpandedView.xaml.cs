using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OpenDynamic.Core.Media.Gestures;

namespace OpenDynamic.App.Widgets.Media.Views;

public partial class MediaExpandedView : UserControl
{
    private readonly MediaWidget _widget;
    private bool _isDraggingHeader;
    private bool _isDraggingProgress;
    private Point _dragStartPoint;
    private ScaleTransform[]? _spectrumTransforms;
    private bool _isRenderingSubscribed;
    private long _lastRenderTime;
    private long _lastSeekTimestampMs;

    public MediaExpandedView(MediaWidget widget)
    {
        _widget = widget ?? throw new ArgumentNullException(nameof(widget));
        DataContext = _widget;
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += OnSizeChanged;
        IsVisibleChanged += (_, _) => UpdateRenderingSubscription();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _spectrumTransforms ??=
        [
            (ScaleTransform)ExpBar0.RenderTransform,
            (ScaleTransform)ExpBar1.RenderTransform,
            (ScaleTransform)ExpBar2.RenderTransform,
            (ScaleTransform)ExpBar3.RenderTransform,
            (ScaleTransform)ExpBar4.RenderTransform,
            (ScaleTransform)ExpBar5.RenderTransform,
            (ScaleTransform)ExpBar6.RenderTransform,
            (ScaleTransform)ExpBar7.RenderTransform,
            (ScaleTransform)ExpBar8.RenderTransform,
            (ScaleTransform)ExpBar9.RenderTransform,
            (ScaleTransform)ExpBar10.RenderTransform,
            (ScaleTransform)ExpBar11.RenderTransform,
            (ScaleTransform)ExpBar12.RenderTransform,
            (ScaleTransform)ExpBar13.RenderTransform,
            (ScaleTransform)ExpBar14.RenderTransform,
            (ScaleTransform)ExpBar15.RenderTransform,
            (ScaleTransform)ExpBar16.RenderTransform,
            (ScaleTransform)ExpBar17.RenderTransform,
            (ScaleTransform)ExpBar18.RenderTransform,
            (ScaleTransform)ExpBar19.RenderTransform,
            (ScaleTransform)ExpBar20.RenderTransform,
            (ScaleTransform)ExpBar21.RenderTransform,
            (ScaleTransform)ExpBar22.RenderTransform,
            (ScaleTransform)ExpBar23.RenderTransform
        ];

        _widget.PropertyChanged -= OnWidgetPropertyChanged;
        _widget.PropertyChanged += OnWidgetPropertyChanged;
        _widget.GestureTriggered -= OnGestureTriggered;
        _widget.GestureTriggered += OnGestureTriggered;
        UpdateProgressFill();
        UpdateRenderingSubscription();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _widget.PropertyChanged -= OnWidgetPropertyChanged;
        _widget.GestureTriggered -= OnGestureTriggered;
        StopRendering();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateProgressFill();
    }

    private void OnWidgetPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MediaWidget.ProgressRatio) or nameof(MediaWidget.CurrentPosition))
        {
            Dispatcher.InvokeAsync(UpdateProgressFill);
        }
        else if (e.PropertyName is nameof(MediaWidget.IsVisualizerActive)
            or nameof(MediaWidget.IsPlaying)
            or nameof(MediaWidget.IsVisibleOnIsland)
            or nameof(MediaWidget.DisplayMode)
            or nameof(MediaWidget.EqualizerVisibility))
        {
            Dispatcher.InvokeAsync(UpdateRenderingSubscription);
        }
    }

    private void UpdateRenderingSubscription()
    {
        if (_widget.IsVisualizerActive &&
            IsLoaded &&
            IsVisible &&
            _widget.DisplayMode == OpenDynamic.Core.Widgets.WidgetDisplayMode.Expanded)
        {
            StartRendering();
        }
        else
        {
            StopRendering();
        }
    }

    private void StartRendering()
    {
        if (_isRenderingSubscribed) return;
        _isRenderingSubscribed = true;
        _lastRenderTime = 0;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopRendering()
    {
        if (!_isRenderingSubscribed) return;
        _isRenderingSubscribed = false;
        CompositionTarget.Rendering -= OnRendering;
        ResetBars();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!_isRenderingSubscribed || _spectrumTransforms == null) return;

        long now = Environment.TickCount64;
        // Limit rendering to ~30 FPS (33 ms interval)
        if (now - _lastRenderTime < 33)
        {
            return;
        }
        _lastRenderTime = now;

        Span<float> bands = stackalloc float[24];
        var service = _widget.SpectrumService;
        if (service != null)
        {
            service.GetExpandedBands(bands);

            for (int i = 0; i < 24; i++)
            {
                // Dynamic GPU scale: [0.10, 1.0] -> Height: [2.8, 28.0] DIP without layout invalidation
                _spectrumTransforms[i].ScaleY = Math.Clamp(0.10 + bands[i] * 0.90, 0.10, 1.0);
            }
        }
    }

    private void ResetBars()
    {
        if (_spectrumTransforms == null) return;
        for (int i = 0; i < _spectrumTransforms.Length; i++)
        {
            _spectrumTransforms[i].ScaleY = 0.10;
        }
    }

    private void UpdateProgressFill()
    {
        var totalWidth = ProgressBarContainer.ActualWidth;
        if (totalWidth <= 0) return;

        var ratio = Math.Clamp(_widget.ProgressRatio, 0.0, 1.0);
        ActiveProgressFill.Width = totalWidth * ratio;
    }

    #region Horizontal Gesture Dragging and Spring Feedback (Phase 13)

    private void OnArtworkHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Ignore if user clicked directly on child button (e.g. ActivateApp button)
        if (e.OriginalSource is DependencyObject dep && FindVisualParent<Button>(dep) != null)
        {
            return;
        }

        _isDraggingHeader = true;
        _dragStartPoint = e.GetPosition(this);
        ArtworkHeaderContainer.CaptureMouse();
        e.Handled = true;
    }

    private void OnArtworkHeaderMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingHeader) return;

        var currentPos = e.GetPosition(this);
        double deltaX = currentPos.X - _dragStartPoint.X;

        if (_widget.IsDecorativeAllowed)
        {
            // Soft elastic displacement during drag
            ArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            ArtworkTranslate.X = Math.Clamp(deltaX * 0.35, -28.0, 28.0);
        }
    }

    private void OnArtworkHeaderMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingHeader) return;

        _isDraggingHeader = false;
        ArtworkHeaderContainer.ReleaseMouseCapture();

        var currentPos = e.GetPosition(this);
        double deltaX = currentPos.X - _dragStartPoint.X;

        bool triggered = _widget.HandleDragDelta(deltaX);
        if (!triggered)
        {
            AnimateSpringReturn();
        }

        e.Handled = true;
    }

    private void OnArtworkHeaderMouseLeave(object sender, MouseEventArgs e)
    {
        if (_isDraggingHeader && e.LeftButton == MouseButtonState.Released)
        {
            _isDraggingHeader = false;
            ArtworkHeaderContainer.ReleaseMouseCapture();
            AnimateSpringReturn();
        }
    }

    private void OnGestureTriggered(object? sender, SwipeGestureAction action)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!_widget.IsDecorativeAllowed)
            {
                ArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, null);
                ArtworkTranslate.X = 0;
                return;
            }

            double bounceTarget = action == SwipeGestureAction.Next ? -18.0 : 18.0;
            TriggerSpringBounce(bounceTarget);
        });
    }

    private void TriggerSpringBounce(double targetOffset)
    {
        ArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        ArtworkTranslate.X = targetOffset;

        var springAnim = new DoubleAnimation(targetOffset, 0.0, TimeSpan.FromMilliseconds(350))
        {
            EasingFunction = new ElasticEase
            {
                Oscillations = 1,
                Springiness = 3,
                EasingMode = EasingMode.EaseOut
            }
        };

        ArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, springAnim);
    }

    private void AnimateSpringReturn()
    {
        if (!_widget.IsDecorativeAllowed)
        {
            ArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            ArtworkTranslate.X = 0;
            return;
        }

        var springAnim = new DoubleAnimation(ArtworkTranslate.X, 0.0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        ArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, springAnim);
    }

    private static T? FindVisualParent<T>(DependencyObject child) where T : DependencyObject
    {
        DependencyObject? parentObject = VisualTreeHelper.GetParent(child);
        if (parentObject == null) return null;
        if (parentObject is T parent) return parent;
        return FindVisualParent<T>(parentObject);
    }

    #endregion

    #region Progress Seek Bar (Isolated from header gestures)

    private void OnProgressTrackClicked(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _isDraggingProgress = true;
        ProgressBarContainer.CaptureMouse();
        SeekFromMouse(e.GetPosition(ProgressBarContainer), forceSeek: true);
    }

    private void OnProgressTrackMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDraggingProgress && e.LeftButton == MouseButtonState.Pressed)
        {
            e.Handled = true;
            SeekFromMouse(e.GetPosition(ProgressBarContainer), forceSeek: false);
        }
    }

    private void OnProgressTrackMouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_isDraggingProgress)
        {
            _isDraggingProgress = false;
            if (ProgressBarContainer.IsMouseCaptured)
            {
                ProgressBarContainer.ReleaseMouseCapture();
            }
            SeekFromMouse(e.GetPosition(ProgressBarContainer), forceSeek: true);
        }
    }

    private void OnProgressTrackLostMouseCapture(object sender, MouseEventArgs e)
    {
        _isDraggingProgress = false;
    }

    private void SeekFromMouse(Point pt, bool forceSeek)
    {
        var totalWidth = ProgressBarContainer.ActualWidth;
        if (totalWidth <= 0) return;

        var ratio = Math.Clamp(pt.X / totalWidth, 0.0, 1.0);
        ActiveProgressFill.Width = totalWidth * ratio;

        long nowMs = Environment.TickCount64;
        if (forceSeek || nowMs - _lastSeekTimestampMs >= 80)
        {
            _lastSeekTimestampMs = nowMs;
            _ = _widget.SeekToRatioAsync(ratio);
        }
    }

    #endregion
}
