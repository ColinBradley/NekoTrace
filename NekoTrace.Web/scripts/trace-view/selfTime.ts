import { formatDuration, formatPercentage } from "./localValueFormatting.ts";
import type { SpanItem } from "./types.ts";

const NO_COVERAGE: readonly number[] = [];

/** The time a span spent outside all of its direct children, followed by its share of the span's total. */
export function getSelfTimeText(span: SpanItem): string {
    return span.selfTimeText ??= formatSelfTime(span);
}

/**
 * The stretches of a span that its direct children cover, as start and end pairs in adjusted time, in
 * order and never overlapping. Children can overlap one another and run past either end of the parent,
 * so each is clipped to the parent and overlapping ones are merged.
 */
export function getChildCoverage(span: SpanItem): readonly number[] {
    return span.childCoverageMs ??= findChildCoverage(span);
}

function formatSelfTime(span: SpanItem): string {
    const totalMs = span.adjustedEndTimeMs - span.adjustedStartTimeMs;
    const coverage = getChildCoverage(span);

    let coveredMs = 0;

    for (let index = 0; index < coverage.length; index += 2) {
        coveredMs += coverage[index + 1]! - coverage[index]!;
    }

    const selfMs = Math.max(0, totalMs - coveredMs);

    // A zero-length span would otherwise read NaN%.
    return totalMs > 0
        ? `${formatDuration(selfMs)} (${formatPercentage(selfMs / totalMs)})`
        : formatDuration(selfMs);
}

function findChildCoverage(span: SpanItem): readonly number[] {
    if (span.children.length === 0) {
        return NO_COVERAGE;
    }

    const endMs = span.adjustedEndTimeMs;
    const coverage: number[] = [];

    let coveredUntilMs = span.adjustedStartTimeMs;

    // Children are held in start order, which is what lets one pass merge them.
    for (const child of span.children) {
        const childStartMs = Math.max(child.adjustedStartTimeMs, coveredUntilMs);
        const childEndMs = Math.min(child.adjustedEndTimeMs, endMs);

        if (childEndMs <= childStartMs) {
            continue;
        }

        if (coverage.length > 0 && childStartMs === coverage[coverage.length - 1]) {
            coverage[coverage.length - 1] = childEndMs;
        } else {
            coverage.push(childStartMs, childEndMs);
        }

        coveredUntilMs = childEndMs;
    }

    return coverage;
}
