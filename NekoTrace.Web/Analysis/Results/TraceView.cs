namespace NekoTrace.Web.Analysis.Results;

/// <summary>One assembled view, available as the analysis result itself or as one of its renderings.</summary>
/// <remarks>
/// <see cref="Model"/> is the result, and <see cref="Text"/> and <see cref="Flat"/> are rendered from it.
/// Each rendering runs only when it is first read, because a request asks for exactly one of the three.
/// The HTTP API serves <c>format=json</c> straight from the model,
/// so rendering text for a large trace up front would be wasted work.
/// </remarks>
internal sealed class TraceView
{
    private readonly Lazy<string> mText;
    private readonly Lazy<string>? mFlat;

    /// <param name="renderFlat">
    /// Null for a view that has no one line per span form, such as the summary or a single span.
    /// Such a view refuses the flat format rather than answering in some other shape,
    /// so a caller never pipes output that only looks like the format it asked for.
    /// </param>
    public TraceView(object model, Func<string> render, Func<string>? renderFlat = null)
    {
        this.Model = model;

        // The renderings are not thread safe,
        // because a view is built and read on the one request thread that asked for it.
        mText = new Lazy<string>(render, LazyThreadSafetyMode.None);
        mFlat = renderFlat is null ? null : new Lazy<string>(renderFlat, LazyThreadSafetyMode.None);
    }

    public object Model { get; }

    public string Text => mText.Value;

    /// <summary>The one line per span rendering, or null where the view has no such form.</summary>
    public string? Flat => mFlat?.Value;

    /// <summary>Set when the request named a span prefix that matched no span, or more than one.</summary>
    public bool IsAmbiguous { get; init; }
}
