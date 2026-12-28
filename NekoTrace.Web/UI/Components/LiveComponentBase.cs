namespace NekoTrace.Web.UI.Components;

using Microsoft.AspNetCore.Components;
using System.Globalization;

/// <summary>
/// A component that renders when telemetry arrives, not only when its viewer does something.
/// Such a component subscribes to its repository's change event itself, and calls <see cref="RequestRefresh"/>.
/// A parent's subscription isn't enough,
/// because Blazor skips a child when its parameters are simple values that haven't changed.
/// </summary>
public abstract class LiveComponentBase : ComponentBase
{
    /// <summary>
    /// How long a component waits after a refresh before it refreshes again.
    /// Telemetry can arrive in many small batches, and this keeps each one from causing a render.
    /// </summary>
    internal const int REFRESH_INTERVAL_MS = 500;

    private readonly CultureInfo mViewerCulture = CultureInfo.CurrentCulture;

    private bool mIsThrottled;
    private bool mHasUnshownChange;

    [Inject]
    public required TimeProvider TimeProvider { get; set; }

    /// <summary>
    /// Renders the component immediately, or once <see cref="REFRESH_INTERVAL_MS"/> has passed since the last refresh.
    /// Several requests in that time cause one render.
    /// Any thread can call this.
    /// </summary>
    protected async void RequestRefresh()
    {
        // This is set before the throttle is checked, and the throttle is lifted before this is read below.
        // In any other order, a request that arrives as the interval ends could be lost.
        Volatile.Write(ref mHasUnshownChange, true);

        if (Interlocked.Exchange(ref mIsThrottled, true))
        {
            return;
        }

        // Cleared before the render, because the render might miss a change that arrives during it.
        Interlocked.Exchange(ref mHasUnshownChange, false);

        await this.InvokeForViewerAsync(this.StateHasChanged);

        await Task.Delay(TimeSpan.FromMilliseconds(REFRESH_INTERVAL_MS), this.TimeProvider);

        Interlocked.Exchange(ref mIsThrottled, false);

        if (Volatile.Read(ref mHasUnshownChange))
        {
            this.RequestRefresh();
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> on the renderer's dispatcher, in the viewer's culture.
    /// Call this instead of <see cref="ComponentBase.InvokeAsync(Action)"/> from an event that telemetry raises.
    /// </summary>
    protected Task InvokeForViewerAsync(Action action) =>
        this.InvokeAsync(
            () =>
            {
                // The event is raised on the thread that received the telemetry, which has the host's culture.
                // The dispatcher can run this on that same thread, so its culture has to be put back.
                var previousCulture = CultureInfo.CurrentCulture;
                CultureInfo.CurrentCulture = mViewerCulture;

                try
                {
                    action();
                }
                finally
                {
                    CultureInfo.CurrentCulture = previousCulture;
                }
            }
        );
}
