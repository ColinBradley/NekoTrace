// Imported for the side effect of defining the element as much as for the types it brings over.
import { TraceViewElement, type TraceViewData } from "./trace-view/index.ts";

/*
 * The Blazor side of the trace view. Nothing under trace-view/ knows what .NET is, and nothing in there may
 * import from outside it - that is what keeps it liftable into a package of its own.
 */

declare const Blazor: {
    navigateTo(url: string, options: { replaceHistoryEntry: boolean }): void;
};

let lastReportedUrl = location.href;

/*
 * Tells Blazor about each URL that the trace view writes. Otherwise, NavigationManager would keep the old URL,
 * and the page would build its links from it.
 *
 * Don't call NavigationManager.NavigateTo from .NET instead. It writes the URL in the browser after a round trip,
 * which undoes any change made in the meantime.
 */
window.addEventListener("locationchange", () => {
    // Blazor.navigateTo writes the entry again, which lands back here.
    if (location.href === lastReportedUrl) {
        return;
    }

    lastReportedUrl = location.href;

    Blazor.navigateTo(location.href, { replaceHistoryEntry: true });
});

// Keeps lastReportedUrl correct after the back and forward buttons.
// Blazor follows the back and forward buttons itself, and they don't raise locationchange.
window.addEventListener("popstate", () => {
    lastReportedUrl = location.href;
});

export function initialize(element: TraceViewElement, trace: TraceViewData) {
    lastReportedUrl = location.href;

    element.trace = trace;
}

/**
 * Adds the update's spans to the element's trace, and replaces the rest of the trace's data.
 * previousSpanCount is the number of spans that the element should already have.
 * Returns false, and changes nothing, when the element has a different trace, no trace, or a different number of spans.
 * The caller then has to send every span with initialize.
 */
export function addSpans(
    element: TraceViewElement,
    update: TraceViewData,
    previousSpanCount: number
): boolean {
    const current = element.trace;

    if (current?.traceId !== update.traceId || current.spans.length !== previousSpanCount) {
        return false;
    }

    element.trace = {
        ...update,
        spans: [...current.spans, ...update.spans].sort((a, b) => a.startTimeMs - b.startTimeMs),
    };

    return true;
}
