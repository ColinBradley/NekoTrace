import type {
    DataFrame,
    DataQueryResponse,
    DataSourceApi,
    GrafanaSpan,
    KeyValue,
    SpanReference,
} from "./grafana.ts";
import {
    SpanKind,
    StatusCode,
    type AttributeValue,
    type SpanData,
    type SpanEvent,
    type SpanLink,
} from "../../NekoTrace.Web/scripts/trace-view/types.ts";

/** The parts of a span that Grafana's data frames and its trace view describe in the same way. */
type SpanDescription = Pick<
    GrafanaSpan,
    | "operationName"
    | "kind"
    | "tags"
    | "instrumentationLibraryName"
    | "instrumentationLibraryVersion"
    | "statusCode"
    | "statusMessage"
    | "logs"
    | "references"
>;

/** A row of a trace's data frame. */
interface SpanRow extends SpanDescription {
    readonly spanID: string;
    readonly parentSpanID?: string;
    readonly serviceTags?: readonly KeyValue[];

    /** Epoch milliseconds. */
    readonly startTime: number;

    /** Milliseconds. */
    readonly duration: number;
}

const SPAN_KINDS_BY_NAME = new Map<string, SpanKind>(
    Object.entries(SpanKind).map(([name, value]) => [name.toLowerCase(), value])
);

const PARENT_REFERENCE_TYPE = "CHILD_OF";

const MICROSECONDS_PER_MS = 1000;

const STATUS_CODES = new Set<unknown>(Object.values(StatusCode));

/**
 * Fetches a trace's spans through its data source, so that Grafana applies the data source's settings and permissions.
 * The result is empty when the data source doesn't have the trace.
 * Throws when the data source reports an error, and when the signal is aborted.
 */
export async function fetchSpans(
    dataSource: DataSourceApi,
    traceId: string,
    timeRange: object,
    signal: AbortSignal
): Promise<SpanData[]> {
    // An already aborted signal raises no abort event, so runQuery wouldn't notice it.
    signal.throwIfAborted();

    const response = await runQuery(
        dataSource,
        {
            requestId: "nekotrace-" + traceId,
            app: "nekotrace-app",
            interval: "1s",
            intervalMs: 1000,
            range: timeRange,
            scopedVars: {},
            startTime: Date.now(),
            timezone: "browser",
            targets: [
                {
                    refId: "A",
                    datasource: { type: dataSource.type, uid: dataSource.uid },
                    queryType: "traceql",
                    query: traceId,
                },
            ],
        },
        signal
    );

    const error = response.errors?.[0] ?? response.error;

    if (error !== undefined) {
        throw new Error(error.message ?? "The data source reported an error without a message.");
    }

    const frame = response.data.find(f => f.fields.some(field => field.name === "spanID"));

    return frame === undefined ? [] : readSpans(frame);
}

function runQuery(dataSource: DataSourceApi, request: object, signal: AbortSignal): Promise<DataQueryResponse> {
    return new Promise((resolve, reject) => {
        let last: DataQueryResponse = { data: [] };

        const subscription = dataSource.query(request).subscribe({
            next: response => last = response,
            error: reject,
            complete: () => resolve(last),
        });

        signal.addEventListener("abort", () => {
            subscription.unsubscribe();
            reject(signal.reason);
        });
    });
}

export function readSpans(frame: DataFrame): SpanData[] {
    const spans: SpanData[] = [];

    for (let index = 0; index < frame.length; index++) {
        const row = Object.fromEntries(frame.fields.map(f => [f.name, f.values[index]])) as unknown as SpanRow;

        spans.push(
            createSpan(row, row.spanID, row.parentSpanID, row.serviceTags, row.startTime, row.duration, 1)
        );
    }

    return spans;
}

/** Converts the spans that Grafana's trace view gives to its extensions. */
export function readGrafanaSpans(grafanaSpans: readonly GrafanaSpan[]): SpanData[] {
    const spans: SpanData[] = [];

    for (let index = 0; index < grafanaSpans.length; index++) {
        // Grafana wraps the spans in proxies, which make reading every attribute of a large trace slow.
        // A property descriptor holds the object behind the proxy.
        // That object is a copy that Grafana made for this plugin, not one that Grafana uses itself.
        const span = Object.getOwnPropertyDescriptor(grafanaSpans, index)!.value as GrafanaSpan;
        const parent = span.references?.find(r => r.refType === PARENT_REFERENCE_TYPE);

        spans.push(
            createSpan(
                span,
                span.spanID,
                parent?.spanID,
                span.process.tags,
                span.startTime / MICROSECONDS_PER_MS,
                span.duration / MICROSECONDS_PER_MS,
                MICROSECONDS_PER_MS
            )
        );
    }

    return spans;
}

function createSpan(
    description: SpanDescription,
    id: string,
    parentSpanId: string | undefined,
    serviceTags: readonly KeyValue[] | undefined,
    startTimeMs: number,
    durationMs: number,
    logTimeUnitsPerMs: number
): SpanData {
    return {
        id,
        parentSpanId: readText(parentSpanId),
        name: description.operationName ?? "",
        kind: SPAN_KINDS_BY_NAME.get(String(description.kind)) ?? SpanKind.Unspecified,
        attributes: {
            ...readAttributes(description.tags),
            // NekoTrace's collector stores the instrumentation library under these same attribute names.
            // The viewer colours spans by otel.library.name by default.
            "otel.library.name": readText(description.instrumentationLibraryName) ?? "",
            "otel.library.version": readText(description.instrumentationLibraryVersion) ?? "",
            ...readAttributes(serviceTags),
        },
        startTimeMs,
        endTimeMs: startTimeMs + durationMs,
        statusCode: readStatusCode(description.statusCode),
        statusMessage: readText(description.statusMessage),
        events: (description.logs ?? []).map((log): SpanEvent => ({
            name: log.name ?? "",
            time: new Date(log.timestamp / logTimeUnitsPerMs).toISOString(),
            attributes: readAttributes(log.fields),
        })),
        links: readLinks(description.references),
    };
}

function readLinks(references: readonly SpanReference[] | null): SpanLink[] {
    return (references ?? [])
        .filter(r => r.refType !== PARENT_REFERENCE_TYPE)
        .map(r => ({
            traceId: readText(r.traceID) ?? null,
            spanId: readText(r.spanID) ?? null,
            attributes: readAttributes(r.tags),
        }));
}

function readAttributes(pairs: readonly KeyValue[] | null | undefined): Record<string, AttributeValue> {
    const attributes: Record<string, AttributeValue> = {};

    for (const { key, value } of pairs ?? []) {
        attributes[key] = value as AttributeValue;
    }

    return attributes;
}

function readStatusCode(value: unknown): StatusCode {
    return STATUS_CODES.has(value) ? value as StatusCode : StatusCode.Unset;
}

function readText(value: unknown): string | undefined {
    return typeof value === "string" && value.length > 0 ? value : undefined;
}
