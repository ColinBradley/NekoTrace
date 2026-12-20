import type { SpanData } from "../../NekoTrace.Web/scripts/trace-view/types.ts";

let latest: { readonly dataSourceUid: string; readonly traceId: string; readonly spans: SpanData[] } | undefined;

/**
 * Keeps the spans of the trace that Grafana is showing, so that the trace page can show them without fetching them again.
 * Only the latest trace is kept, because a trace can be large.
 */
export function keepTrace(dataSourceUid: string, traceId: string, spans: SpanData[]) {
    latest = { dataSourceUid, traceId, spans };
}

export function findKeptSpans(dataSourceUid: string, traceId: string): SpanData[] | undefined {
    return latest?.dataSourceUid === dataSourceUid && latest.traceId === traceId ? latest.spans : undefined;
}
