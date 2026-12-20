/*
 * Remembers whether traces open in NekoTrace or in Grafana's own view.
 * The choice is stored in the browser, not per Grafana user,
 * because the LGTM image signs everyone in as the same anonymous user.
 */

const OPEN_BY_DEFAULT_KEY = "nekotrace-app.openByDefault";
const GRAFANA_VIEW_TRACE_ID_KEY = "nekotrace-app.grafanaViewTraceId";

export function isDefaultView(): boolean {
    return localStorage.getItem(OPEN_BY_DEFAULT_KEY) !== "false";
}

export function setIsDefaultView(value: boolean): void {
    localStorage.setItem(OPEN_BY_DEFAULT_KEY, String(value));
    markPage();
}

/**
 * Updates the attribute on the page's root element that says whether NekoTrace is the default view.
 * While the attribute is set, styles.css hides Grafana's view until NekoTrace can replace it.
 */
export function markPage(): void {
    document.documentElement.toggleAttribute("data-nekotrace-default", isDefaultView());
}

/**
 * Keeps one trace in Grafana's view for this browser tab, even when traces open in NekoTrace by default.
 * Otherwise, going from NekoTrace to Grafana's view would lead straight back to NekoTrace.
 * Only one trace is kept at a time, and undefined clears it.
 */
export function keepInGrafanaView(traceId: string | undefined): void {
    if (traceId === undefined) {
        sessionStorage.removeItem(GRAFANA_VIEW_TRACE_ID_KEY);
    } else {
        sessionStorage.setItem(GRAFANA_VIEW_TRACE_ID_KEY, traceId);
    }
}

export function shouldOpenInNekoTrace(traceId: string): boolean {
    return isDefaultView() && sessionStorage.getItem(GRAFANA_VIEW_TRACE_ID_KEY) !== traceId;
}
