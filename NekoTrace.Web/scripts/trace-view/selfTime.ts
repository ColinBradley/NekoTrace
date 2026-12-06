import { formatDuration, formatPercentage } from "./localValueFormatting.ts";
import type { SpanItem } from "./types.ts";

/**
 * The time a span spent outside all of its direct children, followed by its share of the span's total.
 * Children can overlap one another and run past either end of the parent, so each is clipped to the
 * parent and only their union is taken off.
 */
export function getSelfTimeText(span: SpanItem): string {
    return span.selfTimeText ??= formatSelfTime(span);
}

function formatSelfTime(span: SpanItem): string {
    const totalMs = span.adjustedEndTimeMs - span.adjustedStartTimeMs;
    const selfMs = getSelfTimeMs(span);

    // A zero-length span would otherwise read NaN%.
    return totalMs > 0
        ? `${formatDuration(selfMs)} (${formatPercentage(selfMs / totalMs)})`
        : formatDuration(selfMs);
}

function getSelfTimeMs(span: SpanItem): number {
    const endMs = span.adjustedEndTimeMs;

    let coveredMs = 0;
    let coveredUntilMs = span.adjustedStartTimeMs;

    // Children are held in start order, which is what lets one pass find their union.
    for (const child of span.children) {
        const childStartMs = Math.max(child.adjustedStartTimeMs, coveredUntilMs);
        const childEndMs = Math.min(child.adjustedEndTimeMs, endMs);

        if (childEndMs > childStartMs) {
            coveredMs += childEndMs - childStartMs;
            coveredUntilMs = childEndMs;
        }
    }

    return Math.max(0, (endMs - span.adjustedStartTimeMs) - coveredMs);
}
