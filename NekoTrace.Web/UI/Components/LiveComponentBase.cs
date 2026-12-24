namespace NekoTrace.Web.UI.Components;

using Microsoft.AspNetCore.Components;
using System.Globalization;

/// <summary>
/// A component that renders when telemetry arrives, not only when its viewer does something.
/// Such a component subscribes to its repository's change event itself.
/// A parent's subscription isn't enough,
/// because Blazor skips a child when its parameters are simple values that haven't changed.
/// </summary>
public abstract class LiveComponentBase : ComponentBase
{
    /// <summary>
    /// How long a component waits after a refresh before it refreshes again.
    /// Telemetry can arrive in many small batches, and this keeps each one from causing a render.
    /// </summary>
    protected const int REFRESH_INTERVAL_MS = 500;

    private readonly CultureInfo mViewerCulture = CultureInfo.CurrentCulture;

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
