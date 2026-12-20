const THICKNESS_CSS_PIXELS = 6;

// The gap between a scroll bar and the edge of the canvas.
const MARGIN_CSS_PIXELS = 2;

// The shortest that a scroll bar gets,
// so that it can still be grabbed when only a small part of the trace is visible.
const MIN_LENGTH_CSS_PIXELS = 30;

type ScrollAxis = "horizontal" | "vertical";

/** Where the trace is on the canvas, in device pixels. */
export interface ScrollView {
    /** The canvas x of the start of the trace. */
    readonly left: number;

    /** The canvas y of the top of the trace's first row. */
    readonly top: number;

    readonly contentWidth: number;
    readonly contentHeight: number;

    /** The canvas y at which the rows start to show, below the time line. */
    readonly viewportTop: number;
}

/**
 * The scroll bars drawn over the edges of the trace view's canvas.
 * A bar shows only while the pointer is over the canvas or the minimap,
 * and only when there is something to scroll to.
 * Pointer positions are in device pixels.
 */
export class ScrollBars {

    private readonly canvasElement: HTMLCanvasElement;
    private readonly getView: () => ScrollView;

    private thickness = 0;
    private margin = 0;
    private minLength = 0;

    private isVisible = false;

    /** The bar that is under the pointer or being dragged. */
    private hotAxis?: ScrollAxis;
    private drag?: ScrollBarDrag;

    public color = "#FFF6";
    public hotColor = "#FFFB";

    public constructor(canvasElement: HTMLCanvasElement, getView: () => ScrollView) {
        this.canvasElement = canvasElement;
        this.getView = getView;
    }

    public updateMetrics(devicePixelRatio: number) {
        this.thickness = Math.round(THICKNESS_CSS_PIXELS * devicePixelRatio);
        this.margin = Math.round(MARGIN_CSS_PIXELS * devicePixelRatio);
        this.minLength = Math.round(MIN_LENGTH_CSS_PIXELS * devicePixelRatio);
    }

    /** Whether a bar is under the pointer or being dragged. */
    public get isHot(): boolean {
        return this.hotAxis !== undefined;
    }

    public get isDragging(): boolean {
        return this.drag !== undefined;
    }

    public isDraggedBy(pointerId: number): boolean {
        return this.drag?.pointerId === pointerId;
    }

    public show() {
        this.isVisible = true;
    }

    public hide() {
        this.isVisible = false;
        this.clearHot();
    }

    public updateHot(pointerX: number, pointerY: number) {
        this.setHotAxis(this.isVisible ? this.findAxisAt(pointerX, pointerY) : undefined);
    }

    public clearHot() {
        this.setHotAxis(undefined);
    }

    /** Starts dragging the hot bar. Does nothing when no bar is hot. */
    public beginDrag(pointerId: number, pointerX: number, pointerY: number) {
        if (this.hotAxis === undefined) {
            return;
        }

        this.canvasElement.setPointerCapture(pointerId);

        this.drag = {
            pointerId,
            axis: this.hotAxis,
            startPointerPosition: this.hotAxis === "horizontal" ? pointerX : pointerY,
            startExtent: this.getExtent(this.hotAxis),
        };
    }

    /**
     * Returns the view's left and top that keep the dragged bar under the pointer.
     * Returns the current left and top when there is no bar to drag.
     */
    public getDraggedPosition(pointerX: number, pointerY: number): { left: number; top: number } {
        const { left, top, viewportTop } = this.getView();
        const drag = this.drag;
        const bar = drag === undefined ? undefined : this.getBar(drag.axis);

        if (drag === undefined || bar === undefined) {
            return { left, top };
        }

        const pointerPosition = drag.axis === "horizontal" ? pointerX : pointerY;
        const viewStart = drag.startExtent.clampViewStart(
            drag.startExtent.viewStart
                + ((pointerPosition - drag.startPointerPosition) * bar.scrollPerPixel)
        );

        return drag.axis === "horizontal"
            ? { left: -Math.round(viewStart), top }
            : { left, top: viewportTop - Math.round(viewStart) };
    }

    public endDrag() {
        const drag = this.drag;

        if (drag === undefined) {
            return;
        }

        this.drag = undefined;

        // Releasing capture throws if the pointer no longer exists.
        if (this.canvasElement.hasPointerCapture(drag.pointerId)) {
            this.canvasElement.releasePointerCapture(drag.pointerId);
        }
    }

    public render(canvasContext: CanvasRenderingContext2D) {
        if (!this.isVisible) {
            return;
        }

        const edgeOffset = this.thickness + this.margin;

        for (const axis of ["horizontal", "vertical"] as const) {
            const bar = this.getBar(axis);

            if (bar === undefined) {
                continue;
            }

            const start = Math.round(bar.start);
            const length = Math.round(bar.length);

            canvasContext.fillStyle = axis === this.hotAxis ? this.hotColor : this.color;

            if (axis === "horizontal") {
                canvasContext.fillRect(
                    start,
                    this.canvasElement.height - edgeOffset,
                    length,
                    this.thickness
                );
            } else {
                canvasContext.fillRect(
                    this.canvasElement.width - edgeOffset,
                    start,
                    this.thickness,
                    length
                );
            }
        }
    }

    private setHotAxis(axis: ScrollAxis | undefined) {
        this.hotAxis = axis;
        this.canvasElement.classList.toggle("scroll-bar-hot", axis !== undefined);
    }

    /**
     * Returns the axis of the bar at a canvas position, or undefined when there is none.
     * The margins on both sides of a bar count as part of the bar.
     */
    private findAxisAt(x: number, y: number): ScrollAxis | undefined {
        const hitThickness = this.thickness + (this.margin * 2);

        const isOver = (axis: ScrollAxis, position: number, distanceFromEdge: number) => {
            if (distanceFromEdge < 0 || distanceFromEdge > hitThickness) {
                return false;
            }

            const bar = this.getBar(axis);

            return bar !== undefined
                && position >= bar.start
                && position <= bar.start + bar.length;
        };

        if (isOver("vertical", y, this.canvasElement.width - x)) {
            return "vertical";
        }

        return isOver("horizontal", x, this.canvasElement.height - y)
            ? "horizontal"
            : undefined;
    }

    private getBar(axis: ScrollAxis): ScrollBar | undefined {
        // The vertical bar starts below the time line.
        const trackStart =
            (axis === "horizontal" ? 0 : this.getView().viewportTop) + this.margin;
        const canvasLength =
            axis === "horizontal" ? this.canvasElement.width : this.canvasElement.height;

        // Both bars stop short of the corner where they would cross.
        const trackEnd = canvasLength - this.thickness - (this.margin * 2);

        return this.getExtent(axis).getScrollBar(
            trackStart,
            trackEnd - trackStart,
            this.minLength
        );
    }

    private getExtent(axis: ScrollAxis): ScrollExtent {
        const view = this.getView();

        const extent = axis === "horizontal"
            ? ScrollExtent.fromContent(-view.left, this.canvasElement.width, view.contentWidth)
            : ScrollExtent.fromContent(
                view.viewportTop - view.top,
                this.canvasElement.height - view.viewportTop,
                view.contentHeight
            );

        // A dragged bar keeps the range that it had when the drag started.
        // When the view is panned past the trace, scrolling back shrinks the range.
        // Using the smaller range would make the bar slip away from the pointer.
        return this.drag?.axis === axis
            ? extent.withRangeOf(this.drag.startExtent)
            : extent;
    }
}

/**
 * The visible part of the trace along one axis, and the range that the view can scroll through.
 * All values are in device pixels.
 * Positions are relative to the start of the trace, or to the top of its first row.
 */
class ScrollExtent {

    /**
     * Where the visible part starts.
     * Negative when the view is panned past the start of the trace.
     */
    public readonly viewStart: number;
    private readonly viewLength: number;

    private readonly rangeStart: number;
    private readonly rangeEnd: number;

    private constructor(
        viewStart: number,
        viewLength: number,
        rangeStart: number,
        rangeEnd: number
    ) {
        this.viewStart = viewStart;
        this.viewLength = viewLength;
        this.rangeStart = rangeStart;
        this.rangeEnd = rangeEnd;
    }

    /**
     * Returns the extent for a view of some content.
     * The view can be panned past the content, so the range covers both.
     */
    public static fromContent(
        viewStart: number,
        viewLength: number,
        contentLength: number
    ): ScrollExtent {
        return new ScrollExtent(
            viewStart,
            viewLength,
            Math.min(0, viewStart),
            Math.max(contentLength, viewStart + viewLength)
        );
    }

    public withRangeOf(other: ScrollExtent): ScrollExtent {
        return new ScrollExtent(
            this.viewStart,
            this.viewLength,
            other.rangeStart,
            other.rangeEnd
        );
    }

    /** Returns the nearest view start that keeps the visible part inside the range. */
    public clampViewStart(viewStart: number): number {
        return Math.min(Math.max(viewStart, this.rangeStart), this.rangeEnd - this.viewLength);
    }

    /**
     * Places a scroll bar between trackStart and trackStart + trackLength.
     * Returns undefined when there is nothing to scroll to, or no room for the bar to move.
     */
    public getScrollBar(
        trackStart: number,
        trackLength: number,
        minLength: number
    ): ScrollBar | undefined {
        const rangeLength = this.rangeEnd - this.rangeStart;
        const scrollLength = rangeLength - this.viewLength;

        // Less than a pixel of scrolling is rounding error, so there is nothing to scroll to.
        if (scrollLength < 1) {
            return undefined;
        }

        const length = Math.max(minLength, trackLength * (this.viewLength / rangeLength));
        const travelLength = trackLength - length;

        if (travelLength <= 0) {
            return undefined;
        }

        const scrollPerPixel = scrollLength / travelLength;

        return {
            start: trackStart + ((this.viewStart - this.rangeStart) / scrollPerPixel),
            length,
            scrollPerPixel,
        };
    }
}

/** A scroll bar's place on the canvas, in device pixels along its axis. */
interface ScrollBar {
    readonly start: number;
    readonly length: number;

    /** How far the view scrolls for each pixel that the bar moves. */
    readonly scrollPerPixel: number;
}

/** A scroll bar drag in progress, in canvas device pixels. */
interface ScrollBarDrag {
    readonly pointerId: number;
    readonly axis: ScrollAxis;
    readonly startPointerPosition: number;
    readonly startExtent: ScrollExtent;
}
