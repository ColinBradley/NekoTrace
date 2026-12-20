import { type SpanItem, StatusCode } from "./types.ts";

// The narrowest shift+drag that zooms.
// A shift+click that barely moved would otherwise zoom to a sliver.
const MIN_SELECTION_CSS_PIXELS = 4;

// The gap after each span and below each row.
const SPAN_GAP_CSS_PIXELS = 1;

// The thickness of the outline around the selected span.
const SELECTED_SPAN_BORDER_CSS_PIXELS = 2;

// The smallest width and height of the area inside the selected span's outline.
const MIN_SELECTED_SPAN_CSS_PIXELS = 2;

// The custom property that gives the stylesheet the shape of the trace.
const ASPECT_RATIO_PROPERTY = "--neko-trace-minimap-aspect-ratio";

/** The trace that the minimap draws. */
export interface MinimapContent {
    /** The spans in each row, in start order. */
    readonly spansByRow: readonly (readonly SpanItem[])[];

    readonly startMs: number;
    readonly durationMs: number;

    /**
     * The width of the whole trace divided by its height.
     * Both are as the main view draws them when the trace exactly fits the view's width.
     */
    readonly aspectRatio: number;

    /**
     * The selected span.
     * Undefined when no span is selected, or when the selected span is hidden.
     */
    readonly selectedSpan?: SpanItem;
}

/**
 * The part of the trace that a view shows.
 * Every value is a fraction of the trace's whole width or height.
 * A view can be panned or zoomed out past the trace, so values can be below 0 or above 1.
 */
export interface MinimapArea {
    readonly left: number;
    readonly top: number;
    readonly width: number;
    readonly height: number;
}

/**
 * A shift+drag across the minimap.
 * Every value is a fraction of the trace's whole width or height, from 0 to 1.
 */
export interface MinimapSelection {
    readonly startX: number;
    readonly endX: number;

    /**
     * The pointer's vertical position.
     * Zooming to the selection centres the view on this position.
     */
    readonly pointerY: number;
}

/**
 * What the minimap reads from the main view, and what it asks the main view to do.
 * Every x and y is a fraction of the trace's whole width or height, from 0 to 1.
 */
export interface MinimapHost {
    getContent(): MinimapContent;
    getVisibleArea(): MinimapArea;

    /** Returns the area that zoomToSelection would show. */
    getSelectionArea(selection: MinimapSelection): MinimapArea;

    centreOn(x: number, y: number): void;
    zoomToSelection(selection: MinimapSelection): void;
    resetView(): void;

    /** Handles a turn of the wheel while the pointer is over the given x. */
    scroll(e: WheelEvent, x: number): void;

    /** Redraws the main view and the minimap. */
    render(): void;
}

/**
 * A small map of the whole trace, with a box around the part that the main view shows.
 * The map has its own canvas, and the stylesheet places and sizes that canvas.
 */
export class Minimap {

    private readonly canvasElement: HTMLCanvasElement;
    private readonly canvasContext: CanvasRenderingContext2D;
    private readonly host: MinimapHost;
    private readonly resizeObserver: ResizeObserver;

    /** The spans, kept as an image so that moving the view doesn't draw every span again. */
    private readonly spansCanvas = new OffscreenCanvas(1, 1);
    private isSpansCanvasStale = true;

    private devicePixelRatio = 1;
    private aspectRatioFrameId?: number;
    private aspectRatio?: number;

    /** The pointer that is dragging the view around. */
    private panPointerId?: number;
    private selectionDrag?: SelectionDrag;

    /** Whether the minimap may show. The next render applies a change. */
    public isEnabled = true;

    public shadeColor = "#0009";
    public viewBorderColor = "#FFFC";
    public errorOverlayColor = "rgba(255, 0, 0, .7)";
    public selectedSpanBorderColor = "#dd8451";

    public constructor(canvasElement: HTMLCanvasElement, host: MinimapHost) {
        this.canvasElement = canvasElement;
        this.canvasContext = canvasElement.getContext("2d")!;
        this.host = host;

        canvasElement.addEventListener("pointerdown", this.canvasElement_pointerdown);
        canvasElement.addEventListener("pointermove", this.canvasElement_pointermove);
        canvasElement.addEventListener("pointerup", this.canvasElement_pointerup);
        canvasElement.addEventListener("lostpointercapture", this.canvasElement_lostpointercapture);
        canvasElement.addEventListener("dblclick", this.canvasElement_dblclick);
        canvasElement.addEventListener("wheel", this.canvasElement_wheel);

        this.resizeObserver = new ResizeObserver(this.canvasElement_resized);

        try {
            this.resizeObserver.observe(canvasElement, { box: "device-pixel-content-box" });
        } catch {
            // A browser that can't observe the device pixel content box throws here.
            this.resizeObserver.observe(canvasElement);
        }
    }

    public updateMetrics(devicePixelRatio: number) {
        this.devicePixelRatio = devicePixelRatio;
    }

    /**
     * Makes the next render draw the spans again.
     * Call this when the rows, times, colours or statuses of the spans change.
     * Call this too when errorOverlayColor or the device pixel ratio changes.
     */
    public invalidateSpans() {
        this.isSpansCanvasStale = true;
    }

    public render() {
        const content = this.host.getContent();
        const { width, height } = this.canvasElement;

        this.canvasElement.hidden = !this.isEnabled || content.spansByRow.length === 0;
        this.updateAspectRatio(content.aspectRatio);

        if (this.canvasElement.hidden) {
            return;
        }

        if (this.isSpansCanvasStale) {
            this.renderSpans(content);
            this.isSpansCanvasStale = false;
        }

        this.canvasContext.clearRect(0, 0, width, height);
        this.canvasContext.drawImage(this.spansCanvas, 0, 0);

        const selection = this.getSelection();

        this.renderViewBox(
            selection === undefined
                ? this.host.getVisibleArea()
                : this.host.getSelectionArea(selection)
        );

        // The outline is drawn after the view box, so that the shade outside the box doesn't dim it.
        if (content.selectedSpan !== undefined) {
            this.renderSelectedSpan(content, content.selectedSpan);
        }
    }

    public dispose() {
        this.endSelection();

        this.canvasElement.removeEventListener("pointerdown", this.canvasElement_pointerdown);
        this.canvasElement.removeEventListener("pointermove", this.canvasElement_pointermove);
        this.canvasElement.removeEventListener("pointerup", this.canvasElement_pointerup);
        this.canvasElement.removeEventListener(
            "lostpointercapture",
            this.canvasElement_lostpointercapture
        );
        this.canvasElement.removeEventListener("dblclick", this.canvasElement_dblclick);
        this.canvasElement.removeEventListener("wheel", this.canvasElement_wheel);

        this.resizeObserver.disconnect();

        if (this.aspectRatioFrameId !== undefined) {
            cancelAnimationFrame(this.aspectRatioFrameId);
        }
    }

    private readonly canvasElement_pointerdown = (e: PointerEvent) => {
        if (
            e.button !== 0
            || this.panPointerId !== undefined
            || this.selectionDrag !== undefined
        ) {
            return;
        }

        this.canvasElement.setPointerCapture(e.pointerId);

        const { x, y } = this.getPosition(e);

        if (e.shiftKey) {
            this.selectionDrag = { pointerId: e.pointerId, startX: x, endX: x, pointerY: y };
            this.canvasElement.classList.add("zoom-selecting");

            // Keys are listened for on the window, because the canvas never takes focus.
            window.addEventListener("keydown", this.window_keydown);
            window.addEventListener("keyup", this.window_keyup);
            return;
        }

        this.panPointerId = e.pointerId;
        this.canvasElement.classList.add("panning");
        this.host.centreOn(x, y);
    };

    private readonly canvasElement_pointermove = (e: PointerEvent) => {
        const { x, y } = this.getPosition(e);

        if (e.pointerId === this.panPointerId) {
            this.host.centreOn(x, y);
            return;
        }

        if (e.pointerId !== this.selectionDrag?.pointerId) {
            return;
        }

        // The Shift keyup can go to another window entirely.
        // A pointer move is then the first chance to notice the release.
        if (!e.shiftKey) {
            this.cancelSelection();
            return;
        }

        this.selectionDrag.endX = x;
        this.selectionDrag.pointerY = y;
        this.host.render();
    };

    private readonly canvasElement_pointerup = (e: PointerEvent) => {
        if (e.pointerId === this.panPointerId) {
            this.endPan();
            return;
        }

        if (e.pointerId !== this.selectionDrag?.pointerId) {
            return;
        }

        const selection = this.getSelection();

        this.endSelection();

        if (selection !== undefined) {
            this.host.zoomToSelection(selection);
        }

        this.host.render();
    };

    /**
     * Ends a pan or a selection that has lost its pointer capture.
     * A pointerup ends the pan or selection before the capture is released,
     * so a pan or selection still in progress here lost its capture some other way,
     * such as a pointercancel.
     */
    private readonly canvasElement_lostpointercapture = (e: PointerEvent) => {
        if (e.pointerId === this.panPointerId) {
            this.endPan();
        }

        if (e.pointerId === this.selectionDrag?.pointerId) {
            this.cancelSelection();
        }
    };

    private readonly canvasElement_dblclick = () => {
        this.host.resetView();
    };

    private readonly canvasElement_wheel = (e: WheelEvent) => {
        e.preventDefault();

        if (this.panPointerId === undefined && this.selectionDrag === undefined) {
            this.host.scroll(e, this.getPosition(e).x);
        }
    };

    private readonly window_keydown = (e: KeyboardEvent) => {
        if (e.key === "Escape") {
            this.cancelSelection();
        }
    };

    private readonly window_keyup = (e: KeyboardEvent) => {
        if (e.key === "Shift") {
            this.cancelSelection();
        }
    };

    private readonly canvasElement_resized = (entries: ResizeObserverEntry[]) => {
        const entry = entries[entries.length - 1]!;
        const devicePixelBox = entry.devicePixelContentBoxSize?.[0];

        const width = devicePixelBox?.inlineSize
            ?? Math.round(entry.contentRect.width * this.devicePixelRatio);
        const height = devicePixelBox?.blockSize
            ?? Math.round(entry.contentRect.height * this.devicePixelRatio);

        // The size is zero while the minimap is hidden.
        // Drawing from a canvas with no size throws, so the last size is kept.
        if (width === 0 || height === 0) {
            return;
        }

        this.canvasElement.width = width;
        this.canvasElement.height = height;
        this.spansCanvas.width = width;
        this.spansCanvas.height = height;

        this.invalidateSpans();
        this.render();
    };

    /** Gives the stylesheet the shape of the trace. */
    private updateAspectRatio(aspectRatio: number) {
        if (aspectRatio === this.aspectRatio || !Number.isFinite(aspectRatio)) {
            return;
        }

        this.aspectRatio = aspectRatio;

        // The property is set in the next frame, because a resize callback can call this method.
        // Resizing the minimap during a resize callback makes the browser report
        // a ResizeObserver loop error.
        this.aspectRatioFrameId ??= requestAnimationFrame(() => {
            this.aspectRatioFrameId = undefined;
            this.canvasElement.style.setProperty(ASPECT_RATIO_PROPERTY, `${this.aspectRatio}`);
        });
    }

    /**
     * Returns the selection in progress.
     * Returns undefined when there is no selection, or when the selection is too narrow to zoom to.
     */
    private getSelection(): MinimapSelection | undefined {
        const drag = this.selectionDrag;

        if (drag === undefined) {
            return undefined;
        }

        const cssWidth = Math.abs(drag.endX - drag.startX) * this.canvasElement.clientWidth;

        return cssWidth < MIN_SELECTION_CSS_PIXELS ? undefined : drag;
    }

    private cancelSelection() {
        this.endSelection();
        this.host.render();
    }

    private endSelection() {
        const drag = this.selectionDrag;

        if (drag === undefined) {
            return;
        }

        this.selectionDrag = undefined;

        window.removeEventListener("keydown", this.window_keydown);
        window.removeEventListener("keyup", this.window_keyup);
        this.canvasElement.classList.remove("zoom-selecting");

        this.releasePointer(drag.pointerId);
    }

    private endPan() {
        const pointerId = this.panPointerId;

        if (pointerId === undefined) {
            return;
        }

        this.panPointerId = undefined;
        this.canvasElement.classList.remove("panning");
        this.releasePointer(pointerId);
    }

    private releasePointer(pointerId: number) {
        // Releasing capture throws if the pointer no longer exists.
        if (this.canvasElement.hasPointerCapture(pointerId)) {
            this.canvasElement.releasePointerCapture(pointerId);
        }
    }

    /**
     * Returns the pointer's position as fractions of the minimap's width and height, from 0 to 1.
     * A pointer outside the minimap gets the position of the nearest edge.
     */
    private getPosition(e: MouseEvent): { x: number; y: number } {
        return {
            x: clamp(e.offsetX / this.canvasElement.clientWidth, 0, 1),
            y: clamp(e.offsetY / this.canvasElement.clientHeight, 0, 1),
        };
    }

    private renderSpans(content: MinimapContent) {
        const { width, height } = this.spansCanvas;
        const canvasContext = this.spansCanvas.getContext("2d")!;
        const gap = Math.max(1, Math.round(SPAN_GAP_CSS_PIXELS * this.devicePixelRatio));
        const errorBoxes: SpanBox[] = [];

        // A small span or row is drawn without a gap, because the gap would take up too much of it.
        const rowGap = height / content.spansByRow.length >= gap * 3 ? gap : 0;

        const fillBox = ({ left, top, right, bottom }: SpanBox) => {
            const spanGap = right - left >= gap * 3 ? gap : 0;
            canvasContext.fillRect(left, top, right - left - spanGap, bottom - top - rowGap);
        };

        canvasContext.clearRect(0, 0, width, height);

        for (const rowSpans of content.spansByRow) {
            let paintedRight = 0;
            let paintedErrorRight = 0;

            for (const span of rowSpans) {
                const box = this.getSpanBox(content, span);
                const right = box.right;

                if (span.statusCode === StatusCode.Error && right > paintedErrorRight) {
                    errorBoxes.push(box);
                    paintedErrorRight = right;
                }

                // Skips a span that only covers pixels already taken by earlier spans and their gaps.
                // Many spans of a big trace share a pixel, so skipping them saves drawing time.
                if (right <= paintedRight) {
                    continue;
                }

                canvasContext.fillStyle = span.color;
                fillBox(box);
                paintedRight = right;
            }
        }

        // The error overlays are drawn after all the spans,
        // so that a span sharing pixels with an error can't hide the error.
        canvasContext.fillStyle = this.errorOverlayColor;

        for (const box of errorBoxes) {
            fillBox(box);
        }
    }

    private renderSelectedSpan(content: MinimapContent, span: SpanItem) {
        const { width, height } = this.canvasElement;
        const box = this.getSpanBox(content, span);
        const borderWidth =
            Math.max(1, Math.round(SELECTED_SPAN_BORDER_CSS_PIXELS * this.devicePixelRatio));
        const minLength =
            (MIN_SELECTED_SPAN_CSS_PIXELS * this.devicePixelRatio) + (borderWidth * 2);

        // The outline goes around the outside of the span.
        // At an edge of the minimap, the outline covers part of the span instead.
        const [left, right] = getBoxEdges(
            (box.left - borderWidth) / width,
            (box.right - box.left + (borderWidth * 2)) / width,
            width,
            minLength
        );
        const [top, bottom] = getBoxEdges(
            (box.top - borderWidth) / height,
            (box.bottom - box.top + (borderWidth * 2)) / height,
            height,
            minLength
        );

        this.canvasContext.strokeStyle = this.selectedSpanBorderColor;
        this.canvasContext.lineWidth = borderWidth;
        this.canvasContext.strokeRect(
            left + (borderWidth / 2),
            top + (borderWidth / 2),
            right - left - borderWidth,
            bottom - top - borderWidth
        );
    }

    /**
     * Returns where a span goes on the minimap, in whole device pixels.
     * The box includes the gap after the span and the gap below its row.
     */
    private getSpanBox(content: MinimapContent, span: SpanItem): SpanBox {
        const { width, height } = this.canvasElement;
        const rowHeight = height / content.spansByRow.length;
        const msToPixels = content.durationMs > 0 ? width / content.durationMs : 0;

        const top = Math.floor(span.rowIndex * rowHeight);
        const left = Math.floor((span.adjustedStartTimeMs - content.startMs) * msToPixels);

        return {
            left,
            top,
            right: Math.max(
                left + 1,
                Math.round((span.adjustedEndTimeMs - content.startMs) * msToPixels)
            ),
            bottom: Math.max(top + 1, Math.floor((span.rowIndex + 1) * rowHeight)),
        };
    }

    private renderViewBox(area: MinimapArea) {
        const { width, height } = this.canvasElement;
        const borderWidth = Math.max(1, Math.round(this.devicePixelRatio));

        // At its smallest, the box is only its two borders side by side.
        const minLength = borderWidth * 2;

        const [left, right] = getBoxEdges(area.left, area.width, width, minLength);
        const [top, bottom] = getBoxEdges(area.top, area.height, height, minLength);

        this.canvasContext.fillStyle = this.shadeColor;
        this.canvasContext.fillRect(0, 0, width, top);
        this.canvasContext.fillRect(0, bottom, width, height - bottom);
        this.canvasContext.fillRect(0, top, left, bottom - top);
        this.canvasContext.fillRect(right, top, width - right, bottom - top);

        this.canvasContext.strokeStyle = this.viewBorderColor;
        this.canvasContext.lineWidth = borderWidth;
        this.canvasContext.strokeRect(
            left + (borderWidth / 2),
            top + (borderWidth / 2),
            right - left - borderWidth,
            bottom - top - borderWidth
        );
    }
}

/**
 * Returns where a box starts and ends along one axis of the minimap, in whole pixels.
 * start and length are fractions of canvasLength.
 * The box stays inside the minimap.
 * The box is at least minLength long, unless the minimap itself is shorter.
 */
function getBoxEdges(
    start: number,
    length: number,
    canvasLength: number,
    minLength: number
): [number, number] {
    const from = clamp(start * canvasLength, 0, canvasLength);
    const to = clamp((start + length) * canvasLength, 0, canvasLength);

    const boxLength = Math.min(canvasLength, Math.max(minLength, to - from));
    const boxStart = clamp(((from + to) - boxLength) / 2, 0, canvasLength - boxLength);

    return [Math.round(boxStart), Math.round(boxStart + boxLength)];
}

/** A span's place on the minimap, in device pixels. */
interface SpanBox {
    readonly left: number;
    readonly top: number;
    readonly right: number;
    readonly bottom: number;
}

function clamp(value: number, min: number, max: number): number {
    return Math.min(Math.max(value, min), max);
}

/**
 * A shift+drag in progress.
 * The positions are the same fractions as in MinimapSelection.
 */
interface SelectionDrag {
    readonly pointerId: number;
    readonly startX: number;
    endX: number;
    pointerY: number;
}
