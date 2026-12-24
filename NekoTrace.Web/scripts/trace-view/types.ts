export type AttributeValue =
    | string
    | number
    | boolean
    | null
    | readonly AttributeValue[]
    | { readonly [key: string]: AttributeValue };

export interface SpanEvent {
    readonly name: string;
    readonly time: string;
    readonly attributes: Record<string, AttributeValue>;
}

export interface SpanLink {
    /** The id of the linked span's trace. Null when the id wasn't recorded. */
    readonly traceId: string | null;

    /** The id of the linked span. Null when the id wasn't recorded. */
    readonly spanId: string | null;

    readonly attributes: Record<string, AttributeValue>;
}

export interface SpanData {
    readonly id: string;
    readonly parentSpanId?: string;
    readonly name: string;
    readonly kind: SpanKind;
    readonly attributes: Record<string, AttributeValue>;
    readonly startTimeMs: number;
    readonly endTimeMs: number;
    readonly statusCode: StatusCode;
    readonly statusMessage?: string;
    readonly events: SpanEvent[];

    /** Undefined when the host doesn't supply links. */
    readonly links?: SpanLink[];
}

export interface SpanItem extends SpanData {
    parent?: SpanItem;
    readonly children: SpanItem[];
    color: string;

    /** The duration as it is drawn and listed, worked out once when the span arrives. */
    readonly durationText: string;

    rowIndex: number;

    /** How many rows below this one its subtree took up when last arranged. */
    childrenDepth: number;

    /** Position in the list as it arrived, so that ordering stays put across a resort. */
    readonly sourceIndex: number;

    /** Which clock this span's times came off, as worked out by updateClockGroups. */
    clockGroup: string;

    /** The recorded time, plus this span's clock offset when that adjustment is switched on. */
    adjustedStartTimeMs: number;
    adjustedEndTimeMs: number;

    /** Filled in on first use by getSelfTimeText, and cleared whenever span times or children change. */
    selfTimeText?: string;

    /** Filled in on first use by getChildCoverage, and cleared along with selfTimeText. */
    childCoverageMs?: readonly number[];

    absolutePixelPositionX: number;
    absolutePixelPositionY: number;
    pixelWidth: number;
}

/** The spans that share a value of the attribute that spans are coloured by. */
export interface SpanColorGroup {
    /** The attribute's value. Undefined for the spans without the attribute. */
    readonly value: AttributeValue | undefined;

    readonly color: string;
    spanCount: number;

    /**
     * How many values the group stands for.
     * Only set on the group for the values that are left once every colour is taken.
     */
    otherValueCount?: number;
}

export interface TraceViewData {
    /** The trace's id. The viewer resets its zoom and position when the id changes. */
    readonly traceId: string;

    readonly spans: SpanData[];

    /** The longest a duration of each span across every trace, by span name. */
    readonly maxSpanDurationMsByName?: Record<string, number>;
}

export const SpanKind = {
    Unspecified: 0,
    Internal: 1,
    Server: 2,
    Client: 3,
    Producer: 4,
    Consumer: 5,
} as const;

export type SpanKind = typeof SpanKind[keyof typeof SpanKind];

export const StatusCode = {
    Unset: 0,
    Ok: 1,
    Error: 2,
} as const;

export type StatusCode = typeof StatusCode[keyof typeof StatusCode];

const SPAN_KIND_NAMES = Object.fromEntries(
    Object.entries(SpanKind).map(([name, value]) => [value, name])
) as Record<number, string>;

export function getSpanKindName(kind: SpanKind): string {
    return SPAN_KIND_NAMES[kind] ?? SPAN_KIND_NAMES[SpanKind.Unspecified]!;
}
