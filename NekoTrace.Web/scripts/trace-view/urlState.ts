/**
 * Which spans the viewer keeps in the same block of rows as their parent.
 * A span overruns its parent when both are on the same clock and the span ends later.
 * The values are written to the URL, so changing one breaks saved links.
 */
export const SpanGrouping = {
    /** No spans. Each span goes in the first row below its parent that has room. */
    None: "none",

    /**
     * Spans that don't overrun their parent.
     * Overrunning spans are placed after all the others, wherever there is room below their parent.
     */
    Contained: "contained",

    /** Every span, including those that overrun their parent. */
    All: "all",
} as const;

export type SpanGrouping = typeof SpanGrouping[keyof typeof SpanGrouping];

export const DEFAULT_SPAN_GROUPING: SpanGrouping = SpanGrouping.All;

export interface TraceViewOptions {
    readonly spanGrouping: SpanGrouping;
    readonly adjustClockSkew: boolean;
    readonly highlightSelfTime: boolean;
    readonly showMinimap: boolean;
    readonly expandSpanValues: boolean;

    /** The attribute that spans are coloured by, or undefined for the host's default. */
    readonly spanColorSelector?: string;

    readonly selectedSpanId?: string;
    readonly hiddenSpanNames: Set<string>;
    readonly hiddenSpanIds: Set<string>;
    readonly hiddenAttributeNames: Set<string>;
}

export const queryOptionNames = {
    groupSpans: "groupSpans",
    adjustClockSkew: "adjustClockSkew",
    highlightSelfTime: "highlightSelfTime",
    showMinimap: "showMinimap",
    expandSpanValues: "expandSpanValues",
    spanColorSelector: "SpanColorSelector",
    selectedSpanId: "selectedSpanId",
    hiddenSpanNames: "hiddenSpanNames",
    hiddenSpanIds: "hiddenSpanIds",
    hiddenAttributeNames: "hiddenAttributeNames",
} as const;

export function readOptionsFromUrl(): TraceViewOptions {
    const searchParams = new URL(document.URL).searchParams;

    return {
        spanGrouping: parseSpanGrouping(searchParams.get(queryOptionNames.groupSpans)),
        adjustClockSkew: searchParams.get(queryOptionNames.adjustClockSkew)?.toLowerCase() !== "false",
        highlightSelfTime: searchParams.get(queryOptionNames.highlightSelfTime)?.toLowerCase() === "true",
        showMinimap: searchParams.get(queryOptionNames.showMinimap)?.toLowerCase() !== "false",
        expandSpanValues: searchParams.get(queryOptionNames.expandSpanValues)?.toLowerCase() !== "false",
        spanColorSelector: searchParams.get(queryOptionNames.spanColorSelector) || undefined,
        selectedSpanId: searchParams.get(queryOptionNames.selectedSpanId) ?? undefined,
        hiddenSpanNames: new Set(splitFilterValue(searchParams.get(queryOptionNames.hiddenSpanNames))),
        hiddenSpanIds: new Set(splitFilterValue(searchParams.get(queryOptionNames.hiddenSpanIds))),
        hiddenAttributeNames: new Set(splitFilterValue(searchParams.get(queryOptionNames.hiddenAttributeNames))),
    };
}

function parseSpanGrouping(value: string | null): SpanGrouping {
    switch (value?.toLowerCase()) {
        case SpanGrouping.None:
        // Saved links can still have "false", from when the option was a checkbox.
        case "false":
            return SpanGrouping.None;
        case SpanGrouping.Contained:
            return SpanGrouping.Contained;
        default:
            return DEFAULT_SPAN_GROUPING;
    }
}

/**
 * Reads a list of values separated by "|".
 * A "|" or "\" inside a value has a "\" before it. NameList.cs reads and writes the same format.
 */
export function splitFilterValue(value: string | null | undefined): string[] {
    return (value?.match(/(?:\\[|\\]|[^|])+/g) ?? [])
        .map(v => v.replace(/\\([|\\])/g, "$1"));
}

function joinFilterValues(values: readonly string[]): string {
    return values.map(v => v.replace(/[|\\]/g, "\\$&")).join("|");
}

/**
 * The one way view state is changed: put the parameter in the URL and let whatever is listening for the
 * URL to change do the rest. Nothing applies an option as well as writing it, so the two cannot disagree.
 */
export function writeUrlParameter(name: string, value: string | undefined): void {
    history.replaceState(null, "", buildUrlWithParameter(name, value))
}

/** A link to the current page with one parameter changed, or removed when the value is undefined. */
export function buildUrlWithParameter(name: string, value: string | undefined): string {
    const url = new URL(document.URL);

    if (value === undefined) {
        url.searchParams.delete(name);
    } else {
        url.searchParams.set(name, value);
    }

    return url.toString();
}

/** The given trace URL, with a span of that trace selected. */
export function buildUrlWithSelectedSpan(traceUrl: string, spanId: string): string {
    const url = new URL(traceUrl, document.baseURI);
    url.searchParams.set(queryOptionNames.selectedSpanId, spanId);

    return url.toString();
}

/** A link to the current page with one more value in a pipe separated parameter. */
export function buildUrlWithAddedFilterValue(name: string, added: string): string {
    const current = new URL(document.URL).searchParams.get(name);
    const values = splitFilterValue(current);

    if (!values.includes(added)) {
        values.push(added);
    }

    return buildUrlWithParameter(name, joinFilterValues(values));
}

/*
 * Make history state changes observable.
 */
const originalPushState = history.pushState;
history.pushState = function pushState(...a) {
    originalPushState.apply(this, a);

    window.dispatchEvent(new Event("pushstate"));
    window.dispatchEvent(new Event("locationchange"));
};

const originalReplaceState = history.replaceState;
history.replaceState = function replaceState(...a) {
    originalReplaceState.apply(this, a);

    window.dispatchEvent(new Event("replacestate"));
    window.dispatchEvent(new Event("locationchange"));
};
