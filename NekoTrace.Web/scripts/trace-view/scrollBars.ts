export type ScrollAxis = "horizontal" | "vertical";

/**
 * The visible part of the trace along one axis, and the range that the view can scroll through.
 * All values are in device pixels.
 * Positions are relative to the start of the trace, or to the top of its first row.
 */
export interface ScrollExtent {
    /**
     * Where the visible part starts.
     * Negative when the view is panned past the start of the trace.
     */
    readonly viewStart: number;
    readonly viewLength: number;

    /** The part that the bar can scroll through. It always contains the visible part. */
    readonly rangeStart: number;
    readonly rangeEnd: number;
}

/** A scroll bar's place on the canvas, in device pixels along its axis. */
export interface ScrollBar {
    readonly start: number;
    readonly length: number;

    /** How far the view scrolls for each pixel that the bar moves. */
    readonly scrollPerPixel: number;
}

/**
 * Returns the extent for a view of some content.
 * The view can be panned past the content, so the range covers both.
 */
export function getScrollExtent(
    viewStart: number,
    viewLength: number,
    contentLength: number
): ScrollExtent {
    return {
        viewStart,
        viewLength,
        rangeStart: Math.min(0, viewStart),
        rangeEnd: Math.max(contentLength, viewStart + viewLength),
    };
}

/**
 * Places a scroll bar between trackStart and trackStart + trackLength.
 * Returns undefined when there is nothing to scroll to, or no room for the bar to move.
 */
export function getScrollBar(
    extent: ScrollExtent,
    trackStart: number,
    trackLength: number,
    minLength: number
): ScrollBar | undefined {
    const rangeLength = extent.rangeEnd - extent.rangeStart;
    const scrollLength = rangeLength - extent.viewLength;

    // Less than a pixel of scrolling is rounding error, so there is nothing to scroll to.
    if (scrollLength < 1) {
        return undefined;
    }

    const length = Math.max(minLength, trackLength * (extent.viewLength / rangeLength));
    const travelLength = trackLength - length;

    if (travelLength <= 0) {
        return undefined;
    }

    const scrollPerPixel = scrollLength / travelLength;

    return {
        start: trackStart + ((extent.viewStart - extent.rangeStart) / scrollPerPixel),
        length,
        scrollPerPixel,
    };
}
