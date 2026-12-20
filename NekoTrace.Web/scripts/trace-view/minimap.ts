import { type SpanItem, StatusCode } from "./types.ts";

// The narrowest shift+drag that zooms.
// A shift+click that barely moved would otherwise zoom to a sliver.
const MIN_SELECTION_CSS_PIXELS = 4;

// The gap after each span and below each row.
const SPAN_GAP_CSS_PIXELS = 1;

const SELECTED_SPAN_BORDER_CSS_PIXELS = 2;

// The smallest width and height of the area inside the selected span's outline.
const MIN_SELECTED_SPAN_CSS_PIXELS = 2;

// Sizes in ems are multiples of the canvas element's CSS font size.
const MIN_WIDTH_EM = 10;
const MAX_WIDTH_EM = 30;

// The gap between the minimap and the edges of the canvas.
// The gap has to be wide enough for the scroll bars, which are drawn along the same edges.
const MARGIN_EM = 1;

// The smallest canvas that has room for the minimap.
const MIN_CANVAS_WIDTH_EM = 30;
const MIN_CANVAS_HEIGHT_EM = 10;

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

    /** Redraws the main view and the minimap. */
    render(): void;

    /** Called after a drag on the minimap finishes or is cancelled. */
    dragEnded(): void;
}

/**
 * A small map of the whole trace, with a box around the part that the main view shows.
 * The map is drawn over the bottom right of the trace view's canvas.
 * Canvas positions, such as the pointer's, are in device pixels.
 */
export class Minimap {

    private readonly canvasElement: HTMLCanvasElement;
    private readonly host: MinimapHost;

    /** The spans, kept as an image so that moving the view doesn't draw every span again. */
    private readonly spansCanvas = new OffscreenCanvas(1, 1);
    private isSpansCanvasStale = true;

    private devicePixelRatio = 1;

    /** One em in device pixels. */
    private emLength = 16;

    private isPointerOver = false;
    private drag?: MinimapDrag;

    /** Whether the minimap is turned on. Setting this doesn't redraw the canvas. */
    public isEnabled = true;

    public borderColor = "#555";
    public shadeColor = "#0009";
    public viewBorderColor = "#FFFC";
    public errorOverlayColor = "rgba(255, 0, 0, .7)";
    public selectedSpanBorderColor = "#dd8451";

    public constructor(canvasElement: HTMLCanvasElement, host: MinimapHost) {
        this.canvasElement = canvasElement;
        this.host = host;
    }

    /** Sets the sizes to draw at. cssFontSize is the canvas element's font size in CSS pixels. */
    public updateMetrics(devicePixelRatio: number, cssFontSize: number) {
        this.devicePixelRatio = devicePixelRatio;
        this.emLength = cssFontSize * devicePixelRatio;
    }

    /**
     * Makes the next render draw the spans again.
     * Call this when the rows, times, colours or statuses of the spans change.
     * Call this too when errorOverlayColor or the device pixel ratio changes.
     */
    public invalidateSpans() {
        this.isSpansCanvasStale = true;
    }

    /** Whether the minimap is under the pointer or being dragged on. */
    public get isHot(): boolean {
        return this.isPointerOver || this.isDragging;
    }

    public get isDragging(): boolean {
        return this.drag !== undefined;
    }

    public isDraggedBy(pointerId: number): boolean {
        return this.drag?.pointerId === pointerId;
    }

    /** Whether a canvas position is on the minimap. Always false while the minimap isn't showing. */
    public contains(x: number, y: number): boolean {
        const bounds = this.getBounds();

        return bounds !== undefined
            && x >= bounds.left
            && x < bounds.left + bounds.width
            && y >= bounds.top
            && y < bounds.top + bounds.height;
    }

    public updateHot(pointerX: number, pointerY: number) {
        this.setPointerOver(this.contains(pointerX, pointerY));
    }

    public clearHot() {
        this.setPointerOver(false);
    }

    /**
     * Returns a canvas position as fractions of the minimap's width and height, from 0 to 1.
     * A position outside the minimap gets the fractions of the nearest point on its edge.
     * Both fractions are 0 while the minimap isn't showing.
     */
    public getPosition(canvasX: number, canvasY: number): { x: number; y: number } {
        const bounds = this.getBounds();

        return bounds === undefined
            ? { x: 0, y: 0 }
            : {
                x: clamp((canvasX - bounds.left) / bounds.width, 0, 1),
                y: clamp((canvasY - bounds.top) / bounds.height, 0, 1),
            };
    }

    /**
     * Starts a drag that moves the view, and centres the view on the position under the pointer.
     * With Shift held, the drag selects a range to zoom to instead.
     */
    public beginDrag(e: PointerEvent, pointerX: number, pointerY: number) {
        const { x, y } = this.getPosition(pointerX, pointerY);

        this.canvasElement.setPointerCapture(e.pointerId);
        this.drag = {
            pointerId: e.pointerId,
            isSelection: e.shiftKey,
            startX: x,
            endX: x,
            pointerY: y,
        };

        if (e.shiftKey) {
            this.canvasElement.classList.add("zoom-selecting");

            // Keys are listened for on the window, because the canvas never takes focus.
            window.addEventListener("keydown", this.window_keydown);
            window.addEventListener("keyup", this.window_keyup);

            this.host.render();
        } else {
            this.canvasElement.classList.add("panning");
            this.host.centreOn(x, y);
        }
    }

    /** Moves the view or the end of the selection to the pointer. Does nothing without a drag. */
    public continueDrag(e: PointerEvent, pointerX: number, pointerY: number) {
        const drag = this.drag;

        if (drag === undefined) {
            return;
        }

        // The pointerup or the Shift keyup can go to another window entirely.
        // A pointer move is then the first chance to notice the release.
        if ((e.buttons & 1) === 0 || (drag.isSelection && !e.shiftKey)) {
            this.cancelDrag();
            return;
        }

        // The minimap can stop showing during a drag, such as when the canvas shrinks.
        if (this.getBounds() === undefined) {
            this.cancelDrag();
            return;
        }

        const { x, y } = this.getPosition(pointerX, pointerY);

        if (drag.isSelection) {
            drag.endX = x;
            drag.pointerY = y;
            this.host.render();
        } else {
            this.host.centreOn(x, y);
        }
    }

    /** Ends the drag, and zooms to the selection if there is one. */
    public finishDrag() {
        const selection = this.getSelection();

        if (!this.endDrag()) {
            return;
        }

        if (selection !== undefined) {
            this.host.zoomToSelection(selection);
        }

        this.host.dragEnded();
    }

    /** Ends the drag without zooming. A view that the drag has moved stays where it is. */
    public cancelDrag() {
        if (this.endDrag()) {
            this.host.dragEnded();
        }
    }

    public render(canvasContext: CanvasRenderingContext2D) {
        const bounds = this.getBounds();

        if (bounds === undefined) {
            return;
        }

        const content = this.host.getContent();
        const { left, top, width, height } = bounds;

        if (this.spansCanvas.width !== width || this.spansCanvas.height !== height) {
            this.spansCanvas.width = width;
            this.spansCanvas.height = height;
            this.isSpansCanvasStale = true;
        }

        if (this.isSpansCanvasStale) {
            this.renderSpans(content);
            this.isSpansCanvasStale = false;
        }

        canvasContext.save();
        canvasContext.translate(left, top);

        // Clears what the main view drew here,
        // so that the canvas element's CSS background shows behind the minimap's spans.
        canvasContext.clearRect(0, 0, width, height);
        canvasContext.drawImage(this.spansCanvas, 0, 0);

        this.renderBorder(canvasContext);

        const selection = this.getSelection();

        this.renderViewBox(
            canvasContext,
            selection === undefined
                ? this.host.getVisibleArea()
                : this.host.getSelectionArea(selection)
        );

        // The outline is drawn after the view box,
        // so that the shade outside the box doesn't dim the outline.
        if (content.selectedSpan !== undefined) {
            this.renderSelectedSpan(canvasContext, content, content.selectedSpan);
        }

        canvasContext.restore();
    }

    public dispose() {
        this.endDrag();
    }

    private readonly window_keydown = (e: KeyboardEvent) => {
        if (e.key === "Escape") {
            this.cancelDrag();
        }
    };

    private readonly window_keyup = (e: KeyboardEvent) => {
        if (e.key === "Shift") {
            this.cancelDrag();
        }
    };

    private setPointerOver(isPointerOver: boolean) {
        this.isPointerOver = isPointerOver;
        this.canvasElement.classList.toggle("minimap-hot", isPointerOver);
    }

    /**
     * Returns where the minimap goes on the canvas, in whole device pixels.
     * Returns undefined when the minimap is turned off, has no spans to show or has no room.
     * The height follows the shape of the trace.
     * A tall trace reaches the height limit, and its rows are then squashed to fit.
     */
    private getBounds(): MinimapBounds | undefined {
        const { width: canvasWidth, height: canvasHeight } = this.canvasElement;

        if (
            !this.isEnabled
            || canvasWidth < MIN_CANVAS_WIDTH_EM * this.emLength
            || canvasHeight < MIN_CANVAS_HEIGHT_EM * this.emLength
        ) {
            return undefined;
        }

        const { spansByRow, aspectRatio } = this.host.getContent();

        if (spansByRow.length === 0) {
            return undefined;
        }

        const margin = Math.round(MARGIN_EM * this.emLength);
        const width = Math.round(
            clamp(canvasWidth / 4, MIN_WIDTH_EM * this.emLength, MAX_WIDTH_EM * this.emLength)
        );
        const height = Math.max(1, Math.round(Math.min(width / aspectRatio, canvasHeight / 3)));

        return {
            left: canvasWidth - margin - width,
            top: canvasHeight - margin - height,
            width,
            height,
        };
    }

    /**
     * Returns the selection in progress.
     * Returns undefined when there is no selection, or when the selection is too narrow to zoom to.
     */
    private getSelection(): MinimapSelection | undefined {
        const drag = this.drag;
        const bounds = this.getBounds();

        if (drag === undefined || !drag.isSelection || bounds === undefined) {
            return undefined;
        }

        const selectionWidth = Math.abs(drag.endX - drag.startX) * bounds.width;

        return selectionWidth < MIN_SELECTION_CSS_PIXELS * this.devicePixelRatio
            ? undefined
            : drag;
    }

    /** Clears up after a drag. Returns false when there was no drag. */
    private endDrag(): boolean {
        const drag = this.drag;

        if (drag === undefined) {
            return false;
        }

        this.drag = undefined;

        window.removeEventListener("keydown", this.window_keydown);
        window.removeEventListener("keyup", this.window_keyup);
        this.canvasElement.classList.remove("panning", "zoom-selecting");

        // Releasing capture throws if the pointer no longer exists.
        if (this.canvasElement.hasPointerCapture(drag.pointerId)) {
            this.canvasElement.releasePointerCapture(drag.pointerId);
        }

        return true;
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

    /** Draws a border around the outside of the minimap. */
    private renderBorder(canvasContext: CanvasRenderingContext2D) {
        const { width, height } = this.spansCanvas;
        const borderWidth = Math.max(1, Math.round(this.devicePixelRatio));

        canvasContext.strokeStyle = this.borderColor;
        canvasContext.lineWidth = borderWidth;
        canvasContext.strokeRect(
            -borderWidth / 2,
            -borderWidth / 2,
            width + borderWidth,
            height + borderWidth
        );
    }

    private renderSelectedSpan(
        canvasContext: CanvasRenderingContext2D,
        content: MinimapContent,
        span: SpanItem
    ) {
        const { width, height } = this.spansCanvas;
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

        canvasContext.strokeStyle = this.selectedSpanBorderColor;
        canvasContext.lineWidth = borderWidth;
        canvasContext.strokeRect(
            left + (borderWidth / 2),
            top + (borderWidth / 2),
            right - left - borderWidth,
            bottom - top - borderWidth
        );
    }

    /**
     * Returns where a span goes on the minimap, in whole device pixels from the minimap's top left.
     * The box includes the gap after the span and the gap below its row.
     */
    private getSpanBox(content: MinimapContent, span: SpanItem): SpanBox {
        const { width, height } = this.spansCanvas;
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

    private renderViewBox(canvasContext: CanvasRenderingContext2D, area: MinimapArea) {
        const { width, height } = this.spansCanvas;
        const borderWidth = Math.max(1, Math.round(this.devicePixelRatio));

        // At its smallest, the box is only its two borders side by side.
        const minLength = borderWidth * 2;

        const [left, right] = getBoxEdges(area.left, area.width, width, minLength);
        const [top, bottom] = getBoxEdges(area.top, area.height, height, minLength);

        canvasContext.fillStyle = this.shadeColor;
        canvasContext.fillRect(0, 0, width, top);
        canvasContext.fillRect(0, bottom, width, height - bottom);
        canvasContext.fillRect(0, top, left, bottom - top);
        canvasContext.fillRect(right, top, width - right, bottom - top);

        canvasContext.strokeStyle = this.viewBorderColor;
        canvasContext.lineWidth = borderWidth;
        canvasContext.strokeRect(
            left + (borderWidth / 2),
            top + (borderWidth / 2),
            right - left - borderWidth,
            bottom - top - borderWidth
        );
    }
}

/**
 * Returns where a box starts and ends along one axis of the minimap, in whole pixels.
 * start and length are fractions of minimapLength.
 * The box stays inside the minimap.
 * The box is at least minLength long, unless the minimap itself is shorter.
 */
function getBoxEdges(
    start: number,
    length: number,
    minimapLength: number,
    minLength: number
): [number, number] {
    const from = clamp(start * minimapLength, 0, minimapLength);
    const to = clamp((start + length) * minimapLength, 0, minimapLength);

    const boxLength = Math.min(minimapLength, Math.max(minLength, to - from));
    const boxStart = clamp(((from + to) - boxLength) / 2, 0, minimapLength - boxLength);

    return [Math.round(boxStart), Math.round(boxStart + boxLength)];
}

/** The minimap's place on the canvas, in device pixels. */
interface MinimapBounds {
    readonly left: number;
    readonly top: number;
    readonly width: number;
    readonly height: number;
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
 * A drag on the minimap in progress.
 * The positions are the same fractions as in MinimapSelection.
 */
interface MinimapDrag {
    readonly pointerId: number;

    /** Whether the drag selects a range to zoom to, instead of moving the view. */
    readonly isSelection: boolean;

    readonly startX: number;
    endX: number;
    pointerY: number;
}
