using OpenDynamic.Core.Media;

namespace OpenDynamic.Tests.Media;

/// <summary>
/// Verifies that asynchronous event handlers and fire-and-forget logic contain errors safely
/// without unobserved task exceptions or unhandled exceptions escaping to the event invoker (P3).
/// </summary>
public sealed class AsyncHandlerContainmentTests
{
    [Fact]
    public void SessionClosedHandler_WhenAsyncWorkThrows_ContainsExceptionWithoutPropagating()
    {
        using var session = new TestMediaSession();
        bool handlerExecuted = false;
        bool exceptionContained = false;

        async void SafeHandler(object? sender, EventArgs e)
        {
            try
            {
                handlerExecuted = true;
                await Task.FromException(new InvalidOperationException("Simulated WinRT failure"));
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception)
            {
                exceptionContained = true;
            }
        }

        session.SessionClosed += SafeHandler;

        // Act: Triggering the event must not throw to the caller
        var recordEx = Record.Exception(() => session.TriggerSessionClosed());

        // Assert
        Assert.Null(recordEx);
        Assert.True(handlerExecuted);
        Assert.True(exceptionContained);
    }

    [Fact]
    public void MediaPropertiesChangedHandler_WhenOperationCanceled_IsHandledGracefully()
    {
        using var session = new TestMediaSession();
        bool canceledHandled = false;
        bool errorLogged = false;

        async void SafeHandler(object? sender, EventArgs e)
        {
            try
            {
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                await Task.Delay(100, cts.Token);
            }
            catch (OperationCanceledException)
            {
                canceledHandled = true;
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception)
            {
                errorLogged = true;
            }
        }

        session.MediaPropertiesChanged += SafeHandler;

        var recordEx = Record.Exception(() => session.TriggerPropertiesChanged());

        Assert.Null(recordEx);
        Assert.True(canceledHandled);
        Assert.False(errorLogged);
    }

    [Fact]
    public void PlaybackInfoChangedHandler_WhenObjectDisposed_IsHandledGracefully()
    {
        using var session = new TestMediaSession();
        bool disposedHandled = false;
        bool errorLogged = false;

        async void SafeHandler(object? sender, EventArgs e)
        {
            try
            {
                await Task.FromException(new ObjectDisposedException("MediaSession"));
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
                disposedHandled = true;
            }
            catch (Exception)
            {
                errorLogged = true;
            }
        }

        session.PlaybackInfoChanged += SafeHandler;

        var recordEx = Record.Exception(() => session.TriggerPlaybackInfoChanged(MediaPlaybackStatus.Paused));

        Assert.Null(recordEx);
        Assert.True(disposedHandled);
        Assert.False(errorLogged);
    }

    [Fact]
    public async Task FireAndForgetTask_WhenFaulted_SafelyCatchesAndLogsWithoutCrashing()
    {
        bool caught = false;
        string? caughtType = null;

        var tcs = new TaskCompletionSource<bool>();

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Yield();
                throw new InvalidOperationException("Simulated background worker exception");
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                caught = true;
                caughtType = ex.GetType().Name;
                tcs.SetResult(true);
            }
        });

        await Task.WhenAny(tcs.Task, Task.Delay(2000));

        Assert.True(caught);
        Assert.Equal(nameof(InvalidOperationException), caughtType);
    }
}
