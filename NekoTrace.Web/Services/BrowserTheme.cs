namespace NekoTrace.Web.Services;

/// <summary>
/// Whether the browser's system theme is dark.
/// For components that can't follow the theme through CSS and have to be told.
/// </summary>
/// <remarks>
/// Register as scoped, because each circuit has its own browser.
/// The server can't see the system setting, so <see cref="IsDark"/> starts as a guess of dark.
/// <see cref="UI.Layout.MainLayout"/> replaces the guess with the browser's answer after the first render.
/// </remarks>
public sealed class BrowserTheme
{
    /// <summary>
    /// Raised when <see cref="IsDark"/> changes, and when the browser first reports its theme.
    /// The first report raises the event even if the guess was right.
    /// </summary>
    public event Action? Changed;

    public bool IsDark { get; private set; } = true;

    /// <summary>
    /// Whether the browser has reported its theme. Until then, <see cref="IsDark"/> is a guess.
    /// </summary>
    public bool IsKnown { get; private set; }

    public void SetIsDark(bool isDark)
    {
        if (this.IsKnown && isDark == this.IsDark)
        {
            return;
        }

        this.IsKnown = true;
        this.IsDark = isDark;

        this.Changed?.Invoke();
    }
}
