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

export function initialize(element: TraceViewElement, trace: TraceViewData) {
    lastReportedUrl = location.href;

    element.trace = trace;
}
