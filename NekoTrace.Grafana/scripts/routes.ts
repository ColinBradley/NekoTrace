import { queryOptionNames } from "../../NekoTrace.Web/scripts/trace-view/urlState.ts";

/** The path of this plugin's pages, relative to Grafana's base path. */
export const APP_PATH = "/a/nekotrace-app";

const TRACE_PATH_PREFIX = APP_PATH + "/traces/";
const DATA_SOURCE_PARAMETER = "datasource";

export interface TraceRoute {
    readonly traceId: string;

    /** The uid of the data source that holds the trace. Undefined when the URL leaves it out, as a handwritten link can. */
    readonly dataSourceUid?: string;
}

export function buildTraceUrl(traceId: string, dataSourceUid: string): string {
    const query = new URLSearchParams({ [DATA_SOURCE_PARAMETER]: dataSourceUid });

    return `${TRACE_PATH_PREFIX}${encodeURIComponent(traceId)}?${query}`;
}

/**
 * A template for the URL of a linked span on the trace page.
 * The URL keeps the viewer's options from the given query parameters, except for the selected span.
 * The viewer replaces {traceId} and {spanId} with the linked span's ids.
 * The URL is relative to Grafana's base path.
 */
export function buildSpanLinkUrlTemplate(dataSourceUid: string, currentParameters: URLSearchParams): string {
    const query = new URLSearchParams({ [DATA_SOURCE_PARAMETER]: dataSourceUid });

    for (const name of Object.values(queryOptionNames)) {
        const value = currentParameters.get(name);

        if (value !== null && name !== queryOptionNames.selectedSpanId) {
            query.set(name, value);
        }
    }

    // The placeholders are added by hand because URLSearchParams would escape their braces.
    return `${TRACE_PATH_PREFIX}{traceId}?${query}&${queryOptionNames.selectedSpanId}={spanId}`;
}

/** The trace that a URL is for, or undefined when the URL isn't for a trace. */
export function readTraceRoute(url: URL, basePath: string): TraceRoute | undefined {
    const prefix = basePath + TRACE_PATH_PREFIX;

    if (!url.pathname.startsWith(prefix)) {
        return undefined;
    }

    const traceId = decodeURIComponent(url.pathname.substring(prefix.length)).replace(/\/+$/, "");

    if (traceId.length === 0) {
        return undefined;
    }

    return {
        traceId,
        dataSourceUid: url.searchParams.get(DATA_SOURCE_PARAMETER) ?? undefined,
    };
}

/** The URL of Grafana's own view of a trace, in Explore. The URL is relative to Grafana's base path. */
export function buildExploreUrl(traceId: string, dataSourceUid: string): string {
    const pane = {
        datasource: dataSourceUid,
        queries: [
            {
                refId: "A",
                datasource: { type: "tempo", uid: dataSourceUid },
                queryType: "traceql",
                query: traceId,
            },
        ],
        range: { from: "now-1h", to: "now" },
    };

    const query = new URLSearchParams({ schemaVersion: "1", panes: JSON.stringify({ trace: pane }) });

    return `/explore?${query}`;
}
