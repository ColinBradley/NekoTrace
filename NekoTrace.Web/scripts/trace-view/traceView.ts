import { formatDuration } from "./localValueFormatting.ts";
import { getChildCoverage, getSelfTimeText } from "./selfTime.ts";
import { type SpanData, type SpanItem, SpanKind, StatusCode } from "./types.ts";
import type { TraceViewOptions } from "./urlState.ts";

// It's a bit slow to fetch window.devicePixelRatio, so cache it
let devicePixelRatioCache = window.devicePixelRatio;

const DEFAULT_FONT_SIZE = 14;
const DEFAULT_FONT_FAMILY = "monospace";

// Most specific first: one service can be running as several instances, each with its own clock.
// These are the OpenTelemetry names for it, but what identifies a clock is up to whoever is exporting.
const DEFAULT_CLOCK_GROUP_ATTRIBUTE_NAMES = ["service.instance.id", "service.name"];

// A shift+click that barely moved would otherwise zoom to a sliver.
const MIN_ZOOM_SELECTION_CSS_PIXELS = 4;

// Narrower than this the shading can't be made out, and most spans of a big trace are, zoomed out.
const MIN_CHILD_TIME_SHADING_CSS_PIXELS = 3;

// Span times are epoch milliseconds in a double, which resolves to a fraction of a microsecond. Zoomed
// in further than this, what moves on screen is rounding rather than timing.
const MIN_VISIBLE_WINDOW_MS = 0.001;

const VIEW_ANIMATION_DURATION_MS = 200;

// Wheel ticks come in runs and each one restarts the animation, so a full length one trails the wheel.
const WHEEL_ANIMATION_DURATION_MS = VIEW_ANIMATION_DURATION_MS / 2;

export class TraceRenderer {

    private readonly canvasElement: HTMLCanvasElement;
    private readonly canvasContext: CanvasRenderingContext2D;
    private readonly resizeObserver: ResizeObserver;

    /**
     * The canvas box in whole device pixels, from the last resize callback that reported one. Undefined
     * before the first callback, and on browsers that don't measure a device pixel content box.
     */
    private observedDevicePixelWidth?: number;
    private observedDevicePixelHeight?: number;

    private characterPixelWidth = 1;

    /* Pixel sizes derived from the font size and the device pixel ratio. updateMetrics redoes the lot. */
    private fontSize = DEFAULT_FONT_SIZE;
    private spanInnerPadding = 0;
    private spanHeightInner = 0;
    private spanBorderWidth = 0;
    private spanHeightTotal = 0;
    private spanRowOffset = 0;
    private timeLineHeight = 0;

    private fontFamily = DEFAULT_FONT_FAMILY;
    private baseFontSize = DEFAULT_FONT_SIZE;

    private spans: SpanItem[] = [];
    private filteredSpans: SpanItem[] = [];
    private spansByRow: SpanItem[][] = [];

    private startMs = 0;
    private durationMs = 0;

    private zoomRatio = 1;
    private top = 0;
    private left = 0;

    private isPanning = false;
    private pointerX = 0;
    private pointerY = 0;

    /**
     * Where the pointer was when the drag last moved the view. Kept apart from pointerX/pointerY, which
     * are reset when the pointer leaves - reading them here would turn the next move into a jump.
     */
    private panPointerX = 0;
    private panPointerY = 0;

    private viewAnimation?: ViewAnimation;

    private zoomSelection?: ZoomSelection;

    private readonly selectedSpansParents = new Set<SpanItem>();
    private readonly hotSpansParents = new Set<SpanItem>();
    private hotSpan?: SpanItem;
    private selectedSpan?: SpanItem;

    private activeSpanChangedCallback?: (span?: SpanItem) => void;
    private selectedSpanChangedCallback?: (span?: SpanItem) => void;
    private lastReportedActiveSpanId?: string;

    private spansById = new Map<string, SpanItem>();
    private pendingSelectedSpanId?: string;
    private devicePixelRatioQuery?: MediaQueryList;

    private spanColorSelector = "";
    private hiddenSpanNames = new Set<string>();
    private hiddenSpanIds = new Set<string>();
    private groupSpans = true;
    private adjustClockSkew = false;
    private highlightSelfTime = true;
    private clockGroupAttributeNames = DEFAULT_CLOCK_GROUP_ATTRIBUTE_NAMES;

    /** The shift applied to each clock, keyed by SpanItem.clockGroup. Undefined until it is solved for. */
    private clockOffsetsByGroup?: Map<string, number>;

    public constructor(canvasElement: HTMLCanvasElement) {
        this.canvasElement = canvasElement;
        this.canvasContext = canvasElement.getContext("2d")!;

        canvasElement.addEventListener("pointermove", this.canvasElement_pointermove);
        canvasElement.addEventListener("pointerdown", this.canvasElement_pointerdown);
        canvasElement.addEventListener("pointerup", this.canvasElement_pointerup);
        canvasElement.addEventListener("pointercancel", this.canvasElement_pointerup);
        canvasElement.addEventListener("dblclick", this.canvasElement_dblclick);
        canvasElement.addEventListener("pointerout", this.canvasElement_pointerout);
        canvasElement.addEventListener("wheel", this.canvasElement_wheel);
        canvasElement.addEventListener("lostpointercapture", this.canvasElement_lostpointercapture);

        this.resizeObserver = new ResizeObserver(this.canvasElement_resized);

        try {
            this.resizeObserver.observe(canvasElement, { box: "device-pixel-content-box" });
        } catch {
            // Observing a box it doesn't implement throws, and leaves the element unobserved.
            this.resizeObserver.observe(canvasElement);
        }

        this.reloadStyle();

        this.top = this.timeLineHeight;

        this.resizeCanvas();
        this.watchDevicePixelRatio();
    }

    public spanErrorOverlayColor = "rgba(255, 0, 0, .7)";
    public spanParentOverlayColor = "rgba(255, 255, 255, .2)";
    public spanChildTimeOverlayColor = "rgba(24, 24, 24, .8)";
    public spanActiveBorderColor = "#dd8451";
    public spanHotBorderColor = "#FF8644";
    public spanTransitionBorderColor = "#CCC9";
    public spanTextColor = "#FFF";
    public timeOffsetTextColor = "#FFF";
    public timeLineColor = "#FFF6";
    public hoverTextBackgroundColor = "#000C";
    public hoverTextColor = "#FFF";
    public zoomSelectionShadeColor = "#0009";
    public zoomSelectionBorderColor = "#FFFC";

    public spanBackgroundColors = [
        "#3A4B33",
        "#61594F",
        "#3F4F44",
        "#8E5E37",
        "#004487",
        "#2A9D8F",
        "#00BFFF",
        "#4C4C9D",
        "#A8D676",
        "#5917BC",
        "#8F7842",
        "#9B5DE5",
        "#457B9D",
        "#8F2C9E",
        "#963F3F"
    ];

    /** A canvas takes no CSS, so the colours and the font are read off it as custom properties. */
    public reloadStyle() {
        const computed = getComputedStyle(this.canvasElement);

        const read = (name: string, fallback: string) => {
            const value = computed.getPropertyValue(name).trim();
            return value.length > 0 ? value : fallback;
        };

        this.spanErrorOverlayColor = read("--neko-trace-span-error-overlay-color", this.spanErrorOverlayColor);
        this.spanParentOverlayColor = read("--neko-trace-span-parent-overlay-color", this.spanParentOverlayColor);
        this.spanChildTimeOverlayColor = read("--neko-trace-span-child-time-overlay-color", this.spanChildTimeOverlayColor);
        this.spanActiveBorderColor = read("--neko-trace-span-active-border-color", this.spanActiveBorderColor);
        this.spanHotBorderColor = read("--neko-trace-span-hot-border-color", this.spanHotBorderColor);
        this.spanTransitionBorderColor = read("--neko-trace-span-transition-border-color", this.spanTransitionBorderColor);
        this.spanTextColor = read("--neko-trace-span-text-color", this.spanTextColor);
        this.timeOffsetTextColor = read("--neko-trace-time-offset-text-color", this.timeOffsetTextColor);
        this.timeLineColor = read("--neko-trace-time-line-color", this.timeLineColor);
        this.hoverTextBackgroundColor = read("--neko-trace-hover-text-background-color", this.hoverTextBackgroundColor);
        this.hoverTextColor = read("--neko-trace-hover-text-color", this.hoverTextColor);
        this.zoomSelectionShadeColor = read("--neko-trace-zoom-selection-shade-color", this.zoomSelectionShadeColor);
        this.zoomSelectionBorderColor = read("--neko-trace-zoom-selection-border-color", this.zoomSelectionBorderColor);

        const palette = splitList(read("--neko-trace-span-colors", ""));

        if (palette.length > 0) {
            this.spanBackgroundColors = palette;
        }

        this.fontFamily = read("--neko-trace-font-family", DEFAULT_FONT_FAMILY);

        const fontSize = Number.parseFloat(read("--neko-trace-font-size", ""));
        this.baseFontSize = Number.isFinite(fontSize) && fontSize > 0 ? fontSize : DEFAULT_FONT_SIZE;

        this.restyle();
    }

    /**
     * Re-derives everything downstream of the font size and the palette. Row heights come off the font
     * size, so this is a relayout and not only a repaint.
     */
    private restyle() {
        this.updateMetrics();
        this.updateSpanColors();
        this.arrangeSpans();
        this.updateSpanLocations();
        this.render();
    }

    /** Re-derives every pixel size, and the character width the text fitting is measured in. */
    private updateMetrics() {
        this.fontSize = Math.round(this.baseFontSize * devicePixelRatioCache);
        this.spanInnerPadding = Math.round(this.fontSize * 0.3);
        this.spanHeightInner = Math.round(this.fontSize + (this.spanInnerPadding * 2));
        this.spanBorderWidth = Math.round(2 * devicePixelRatioCache);
        this.spanHeightTotal = this.spanHeightInner + (this.spanBorderWidth * 2);
        this.spanRowOffset = this.spanHeightTotal;
        this.timeLineHeight = this.fontSize + this.spanInnerPadding;

        this.canvasContext.font = `${this.fontSize}px ${this.fontFamily}`;
        this.characterPixelWidth = this.canvasContext.measureText("L").width || 1;
    }

    /**
     * Sizes the backing store to the box CSS gave the canvas. Never writes the CSS size, or it loops.
     *
     * A backing store that isn't exactly the device pixels the box covers gets scaled to fit, and the whole
     * view goes soft. Only the device pixel content box measures that; clientWidth is CSS pixels already
     * rounded, and a grid track of `1fr` lands on a fraction most of the time. The rounding below is the
     * fallback for browsers that don't report one, and for the calls made outside a resize callback.
     */
    private resizeCanvas() {
        const width = Math.max(1, this.observedDevicePixelWidth
            ?? Math.round(this.canvasElement.clientWidth * devicePixelRatioCache));
        const height = Math.max(1, this.observedDevicePixelHeight
            ?? Math.round(this.canvasElement.clientHeight * devicePixelRatioCache));

        if (this.canvasElement.width === width && this.canvasElement.height === height) {
            return false;
        }

        this.canvasElement.width = width;
        this.canvasElement.height = height;

        return true;
    }

    /** Where the spans start on the timeline, in the same milliseconds the spans carry. */
    public get traceStartMs(): number {
        return this.startMs;
    }

    public setSpanColorSelector(value: string) {
        if (this.spanColorSelector === value) {
            return;
        }

        this.spanColorSelector = value;

        this.updateSpanColors();
        this.render();
    }

    public setSpans(spans: SpanData[]) {
        // A page created hidden gets no frames and so no resize callback; this is the other point at
        // which the canvas is known to be laid out.
        this.resizeCanvas();

        this.spans = spans.map((s, index) => (
            {
                ...s,
                children: [],
                rowIndex: 0,
                childrenDepth: 0,
                absolutePixelPositionX: 0,
                absolutePixelPositionY: 0,
                pixelWidth: 0,
                sourceIndex: index,
                clockGroup: "",
                adjustedStartTimeMs: s.startTimeMs,
                adjustedEndTimeMs: s.endTimeMs,
                durationText: formatDuration(s.endTimeMs - s.startTimeMs),
                color: "red",
            }
        ));

        this.spansById = new Map(this.spans.map(s => [s.id, s]));

        for (const span of this.spans) {
            if (span.parentSpanId === undefined) {
                continue;
            }

            span.parent = this.spansById.get(span.parentSpanId);
        }

        this.updateClockGroups();
        this.updateSpanTimes();
        this.arrangeSpans();
        this.updateSpanLocations();
        this.updateSpanColors();

        this.applySelectedSpanId(this.pendingSelectedSpanId);

        this.render();
    }

    /** Raised on hover as well as on click - it drives what the detail panel is showing. */
    public setActiveSpanChangedCallback(callback: (span?: SpanItem) => void) {
        this.activeSpanChangedCallback = callback;
    }

    /** Raised only when a span is actually picked, which is the one worth putting in the URL. */
    public setSelectedSpanChangedCallback(callback: (span?: SpanItem) => void) {
        this.selectedSpanChangedCallback = callback;
    }

    private readonly canvasElement_pointermove = (e: PointerEvent) => {
        this.pointerX = e.offsetX * devicePixelRatioCache;
        this.pointerY = e.offsetY * devicePixelRatioCache;

        if (this.zoomSelection !== undefined) {
            // The pointerup or the Shift keyup can go to another window entirely, and this is the next
            // chance to notice either is gone.
            if (!e.shiftKey || (e.buttons & 1) === 0) {
                this.cancelZoomSelection();
                return;
            }

            this.zoomSelection.endX = this.clampToCanvasX(this.pointerX);
            this.zoomSelection.pointerY = this.pointerY;

            this.render();
            return;
        }

        if (this.isPanning) {
            // Measured off the pointer rather than taken from movementX, so the view keeps pace with the
            // cursor: these are device pixels, which is what left and top are in, and movementX is not.
            this.panBy(this.pointerX - this.panPointerX, this.pointerY - this.panPointerY);

            this.panPointerX = this.pointerX;
            this.panPointerY = this.pointerY;
        }

        this.setHotSpan();

        this.render();
    };

    private readonly canvasElement_pointerdown = (e: PointerEvent) => {
        if (this.zoomSelection !== undefined) {
            return;
        }

        if (e.shiftKey && e.button === 0) {
            // The band is drawn against the view as it stands, which has to hold still under it.
            this.stopViewAnimation();
            this.beginZoomSelection(e);
            return;
        }

        this.canvasElement.setPointerCapture(e.pointerId);
        this.canvasElement.classList.add("panning");

        this.panPointerX = e.offsetX * devicePixelRatioCache;
        this.panPointerY = e.offsetY * devicePixelRatioCache;
        this.isPanning = true;

        if (this.hotSpan !== undefined) {
            this.setSelectedSpan(this.hotSpan);
        }
    };

    private readonly canvasElement_pointerup = (e: PointerEvent) => {
        if (this.zoomSelection !== undefined) {
            if (e.pointerId !== this.zoomSelection.pointerId) {
                return;
            }

            const selection = this.endZoomSelection()!;

            if (e.type === "pointerup") {
                this.zoomToPixelRange(selection.startX, this.clampToCanvasX(e.offsetX * devicePixelRatioCache));
            }

            this.setHotSpan();
            this.render();
            return;
        }

        if (this.isPanning) {
            this.canvasElement.releasePointerCapture(e.pointerId);
            this.canvasElement.classList.remove("panning");
            this.isPanning = false;
        }
    };

    /** pointerup has already ended the drag by the time this fires, so one still running lost its capture some other way. */
    private readonly canvasElement_lostpointercapture = (e: PointerEvent) => {
        if (e.pointerId === this.zoomSelection?.pointerId) {
            this.cancelZoomSelection();
        }
    };

    private readonly window_keydown = (e: KeyboardEvent) => {
        if (e.key === "Escape") {
            this.cancelZoomSelection();
        }
    };

    private readonly window_keyup = (e: KeyboardEvent) => {
        if (e.key === "Shift") {
            this.cancelZoomSelection();
        }
    };

    private cancelZoomSelection() {
        if (this.endZoomSelection() === undefined) {
            return;
        }

        this.setHotSpan();
        this.render();
    }

    private beginZoomSelection(e: PointerEvent) {
        this.canvasElement.setPointerCapture(e.pointerId);
        this.canvasElement.classList.add("zoom-selecting");

        const x = this.clampToCanvasX(e.offsetX * devicePixelRatioCache);

        this.zoomSelection = {
            pointerId: e.pointerId,
            startX: x,
            endX: x,
            pointerY: e.offsetY * devicePixelRatioCache,
        };

        // Following the spans the drag sweeps across would churn the detail panel for nothing.
        this.hotSpan = undefined;
        this.hotSpansParents.clear();
        this.reportActiveSpan();

        // Listened for on the window because the canvas never takes focus.
        window.addEventListener("keydown", this.window_keydown);
        window.addEventListener("keyup", this.window_keyup);

        this.render();
    }

    private endZoomSelection(): ZoomSelection | undefined {
        const selection = this.zoomSelection;

        if (selection === undefined) {
            return undefined;
        }

        this.zoomSelection = undefined;

        window.removeEventListener("keydown", this.window_keydown);
        window.removeEventListener("keyup", this.window_keyup);
        this.canvasElement.classList.remove("zoom-selecting");

        // After a pointercancel the pointer can be gone, and releasing one that is throws.
        if (this.canvasElement.hasPointerCapture(selection.pointerId)) {
            this.canvasElement.releasePointerCapture(selection.pointerId);
        }

        return selection;
    }

    /** Fits a range of canvas x to the canvas width, holding its centre still when the zoom limit cuts it short. */
    private zoomToPixelRange(fromX: number, toX: number) {
        const selectionWidth = Math.abs(toX - fromX);

        if (selectionWidth < MIN_ZOOM_SELECTION_CSS_PIXELS * devicePixelRatioCache) {
            return;
        }

        const canvasWidth = this.canvasElement.width;
        const centreContentPosition = (((fromX + toX) / 2) - this.left) / (canvasWidth * this.zoomRatio);
        const zoomRatio = this.clampZoomRatio(this.zoomRatio * (canvasWidth / selectionWidth));

        this.animateViewTo({
            zoomRatio,
            left: (canvasWidth / 2) - (centreContentPosition * (canvasWidth * zoomRatio)),
            top: this.top,
        });
    }

    private animateViewTo(target: ViewState, durationMs = VIEW_ANIMATION_DURATION_MS) {
        this.stopViewAnimation();

        if (matchMedia("(prefers-reduced-motion: reduce)").matches) {
            this.applyView(target);
            return;
        }

        this.viewAnimation = {
            from: { zoomRatio: this.zoomRatio, left: this.left, top: this.top },
            to: target,
            startTimeMs: performance.now(),
            durationMs,
            frameId: requestAnimationFrame(this.viewAnimation_frame),
        };
    }

    /** Leaves the view wherever the animation had got to, for whatever interrupted it to carry on from. */
    private stopViewAnimation() {
        if (this.viewAnimation === undefined) {
            return;
        }

        cancelAnimationFrame(this.viewAnimation.frameId);
        this.viewAnimation = undefined;
    }

    private readonly viewAnimation_frame = (timeMs: number) => {
        const animation = this.viewAnimation;

        if (animation === undefined) {
            return;
        }

        // A frame's timestamp is when the frame began, which can be a little before the animation did.
        const progress = Math.min(1, Math.max(0, (timeMs - animation.startTimeMs) / animation.durationMs));

        if (progress < 1) {
            animation.frameId = requestAnimationFrame(this.viewAnimation_frame);
            this.applyView(interpolateView(animation.from, animation.to, this.canvasElement.width, easeOutCubic(progress)));
        } else {
            this.viewAnimation = undefined;
            this.applyView(animation.to);
        }
    };

    private applyView(view: ViewState) {
        this.zoomRatio = view.zoomRatio;
        this.left = view.left;
        this.top = view.top;

        this.updateSpanLocations();

        // The spans move under a pointer that doesn't.
        this.setHotSpan();

        this.render();
    }

    /** Never short of fitting the whole trace, so a trace shorter than the limit can still be reset. */
    private get maxZoomRatio(): number {
        return Math.max(1, this.durationMs / MIN_VISIBLE_WINDOW_MS);
    }

    private clampZoomRatio(zoomRatio: number): number {
        return Math.min(zoomRatio, this.maxZoomRatio);
    }

    private clampToCanvasX(x: number): number {
        return Math.min(Math.max(x, 0), this.canvasElement.width);
    }

    private readonly canvasElement_dblclick = () => {
        // Reset
        this.animateViewTo({ zoomRatio: 1, left: 0, top: this.timeLineHeight });

        this.setSelectedSpan(undefined);

        this.setHotSpan();

        this.render();
    };

    private readonly canvasElement_pointerout = (e: PointerEvent) => {
        this.hotSpan = undefined;
        this.hotSpansParents.clear();
        this.pointerX = -1;
        this.pointerY = -1;

        this.reportActiveSpan();

        this.render();
    };

    private readonly canvasElement_wheel = (e: WheelEvent) => {
        e.preventDefault();

        // Be a bit less speedy on trackpads (or mice with high resolution scrolling)
        const isTrackpad = e.deltaMode === WheelEvent.DOM_DELTA_PIXEL;
        const scrollFactor = isTrackpad ? 0.2 : 1;

        const isHorizontalScroll = Math.abs(e.deltaX) > Math.abs(e.deltaY);

        if (e.altKey) {
            // Pan via vertical scrolling with shift+alt
            const deltaX = e.shiftKey ? e.deltaY : e.deltaX;
            const deltaY = e.shiftKey ? e.deltaX : e.deltaY;

            this.panBy(-Math.round(deltaX * scrollFactor), -Math.round(deltaY * scrollFactor));
        } else if (isHorizontalScroll) {
            // Pan via horizontal scrolling
            this.panBy(-Math.round(e.deltaX * scrollFactor), 0);
        } else {
            // Zoom
            const zoomIntensity = isTrackpad ? 0.05 : 0.3;
            const scale = e.deltaY > 0 ? (1 - zoomIntensity) : (1 + zoomIntensity);

            // A tick landing mid-animation builds on where the view was heading, or a fast spin would get
            // a single tick's worth of zoom from wherever the view had reached.
            const zoomRatio = this.clampZoomRatio((this.viewAnimation?.to.zoomRatio ?? this.zoomRatio) * scale);

            // Anchored on what is under the pointer now rather than at the animation's end, since that is
            // what the reader is looking at.
            const scrolledContentPosition = (this.pointerX - this.left) / (this.canvasElement.width * this.zoomRatio);

            const target = {
                zoomRatio,
                left: this.pointerX - (scrolledContentPosition * (this.canvasElement.width * zoomRatio)),
                top: this.viewAnimation?.to.top ?? this.top,
            };

            this.animateViewTo(target, WHEEL_ANIMATION_DURATION_MS);

            return;
        }

        this.render();
    };

    /** Moves the animation's whole path along with the view, so a zoom in flight carries on rather than snapping back. */
    private panBy(deltaX: number, deltaY: number) {
        this.left += deltaX;
        this.top += deltaY;

        const animation = this.viewAnimation;

        if (animation === undefined) {
            return;
        }

        const shift = (view: ViewState): ViewState => ({ ...view, left: view.left + deltaX, top: view.top + deltaY });

        animation.from = shift(animation.from);
        animation.to = shift(animation.to);
    }

    private readonly canvasElement_resized = (entries: ResizeObserverEntry[]) => {
        const devicePixelBox = entries[entries.length - 1]?.devicePixelContentBoxSize?.[0];

        // Zero is a box that isn't being painted rather than a measurement of one, and taking it at its
        // word collapses the canvas to a pixel. Fall back to the CSS size until it is painted again.
        this.observedDevicePixelWidth = devicePixelBox?.inlineSize || undefined;
        this.observedDevicePixelHeight = devicePixelBox?.blockSize || undefined;

        if (this.resizeCanvas()) {
            this.updateSpanLocations();
        }

        this.render();
    };

    private readonly devicePixelRatio_changed = () => {
        devicePixelRatioCache = window.devicePixelRatio;

        this.observedDevicePixelWidth = undefined;
        this.observedDevicePixelHeight = undefined;

        this.watchDevicePixelRatio();
        this.resizeCanvas();
        this.restyle();
    };

    /**
     * There is no devicePixelRatio event. A media query pinned to the current value stops matching when it
     * changes, and reports only once, so it is replaced each time.
     */
    private watchDevicePixelRatio() {
        this.devicePixelRatioQuery = matchMedia(`(resolution: ${devicePixelRatioCache}dppx)`);
        this.devicePixelRatioQuery.addEventListener("change", this.devicePixelRatio_changed, { once: true });
    }

    /**
     * The view holds no option of its own - the host owns them and pushes them in, which is what lets the
     * same renderer sit behind a query string, a settings panel, or nothing at all.
     */
    public setOptions(options: TraceViewOptions) {
        const isTimingChanged = options.adjustClockSkew !== this.adjustClockSkew;
        const isArrangeNeeded =
            isTimingChanged
            || options.groupSpans !== this.groupSpans
            || !isSameSet(options.hiddenSpanNames, this.hiddenSpanNames)
            || !isSameSet(options.hiddenSpanIds, this.hiddenSpanIds);
        const isRenderNeeded = options.highlightSelfTime !== this.highlightSelfTime;

        this.groupSpans = options.groupSpans;
        this.adjustClockSkew = options.adjustClockSkew;
        this.highlightSelfTime = options.highlightSelfTime;
        this.hiddenSpanNames = options.hiddenSpanNames;
        this.hiddenSpanIds = options.hiddenSpanIds;

        this.applySelectedSpanId(options.selectedSpanId);

        if (!isArrangeNeeded) {
            if (isRenderNeeded) {
                this.render();
            }

            return;
        }

        if (isTimingChanged) {
            this.updateSpanTimes();
        }

        this.arrangeSpans();
        this.updateSpanLocations();
        this.render();
    }

    /** A selection can arrive before the spans it names, so the id is kept and reapplied once they land. */
    private applySelectedSpanId(spanId?: string) {
        this.pendingSelectedSpanId = spanId;

        if (spanId === this.selectedSpan?.id) {
            return;
        }

        const span = spanId === undefined ? undefined : this.spansById.get(spanId);

        if (spanId !== undefined && span === undefined) {
            return;
        }

        this.applySelection(span);
        this.reportActiveSpan();
        this.render();
    }

    private setSelectedSpan(span?: SpanItem) {
        this.pendingSelectedSpanId = span?.id;

        this.applySelection(span);

        this.selectedSpanChangedCallback?.(span);

        this.reportActiveSpan();
        this.render();
    }

    private applySelection(span?: SpanItem) {
        this.selectedSpan = span;

        if (span === undefined) {
            this.selectedSpansParents.clear();
        } else {
            populateParents(this.selectedSpansParents, span);
        }
    }

    /** What the detail panel shows: whatever is under the pointer, or the pick when nothing is. */
    private reportActiveSpan() {
        const activeSpan = this.hotSpan ?? this.selectedSpan;

        if (this.lastReportedActiveSpanId === activeSpan?.id) {
            return;
        }

        this.lastReportedActiveSpanId = activeSpan?.id;
        this.activeSpanChangedCallback?.(activeSpan);
    }

    private setHotSpan() {
        // The inverse of the absolutePixelPositionY a row is drawn at.
        const hotRowIndex = Math.floor((this.pointerY - this.top) / this.spanRowOffset);

        this.hotSpan =
            (this.spansByRow[hotRowIndex] ?? [])
                .find(s =>
                    (this.left + s.absolutePixelPositionX) < this.pointerX
                    && (this.left + s.absolutePixelPositionX + s.pixelWidth) > this.pointerX
                );

        if (this.hotSpan === undefined) {
            this.hotSpansParents.clear();
        } else {
            populateParents(this.hotSpansParents, this.hotSpan);
        }

        this.reportActiveSpan();
    }

    private arrangeSpans() {
        this.spansByRow = [];

        // reset for fresh arrange
        for (const span of this.spans) {
            span.rowIndex = 0;
            span.childrenDepth = 0;
        }

        let spansToRemove = (this.hiddenSpanNames.size > 0 || this.hiddenSpanIds.size > 0)
            ? new Set(
                this.spans
                    .filter(s => this.hiddenSpanNames.has(s.name) || this.hiddenSpanIds.has(s.id))
                    .flatMap(s => [...getSpansDepthFirst(s)])
            )
            : undefined;

        this.filteredSpans =
            spansToRemove === undefined
                ? this.spans
                : this.spans.filter(s => !spansToRemove.has(s));

        if (this.groupSpans) {
            let spansDepthFirst = this.filteredSpans
                .filter(s => s.parent === undefined)
                .flatMap(s => [...getSpansDepthFirst(s)]);

            if (spansToRemove !== undefined) {
                spansDepthFirst = spansDepthFirst.filter(s => !spansToRemove.has(s));
            }

            for (const span of spansDepthFirst) {
                let isInserted = false;
                const isInSiblingSpan = (span.earlierSibling?.adjustedEndTimeMs ?? 0) > span.adjustedStartTimeMs;

                let rowIndex = isInSiblingSpan
                    ? span.earlierSibling!.rowIndex + span.earlierSibling!.childrenDepth + 1
                    : (span.parent?.rowIndex ?? -1) + 1;

                for (; rowIndex < this.spansByRow.length; rowIndex++) {
                    const rowSpans = this.spansByRow[rowIndex];
                    if (rowSpans[rowSpans.length - 1].adjustedEndTimeMs > span.adjustedStartTimeMs) {
                        continue;
                    }

                    span.rowIndex = rowIndex;
                    rowSpans.push(span);
                    isInserted = true;
                    break;
                }

                if (!isInserted) {
                    span.rowIndex = this.spansByRow.length;
                    this.spansByRow.push([span]);
                }

                span.absolutePixelPositionY = this.spanRowOffset * span.rowIndex;

                for (let depth = 1, parent = span.parent; parent !== undefined; depth++, parent = parent.parent) {
                    if (parent.childrenDepth < depth) {
                        parent.childrenDepth = depth;
                    }
                }
            }
        } else {
            const placedSpans = new Set<SpanItem>();

            // A child can start before its parent, so start order is not parents first. Placing the
            // ancestors on demand is what keeps a span below the one it descends from. Hiding a span
            // hides its descendants too, so an ancestor of anything filtered in is also filtered in.
            const placeSpan = (span: SpanItem) => {
                if (placedSpans.has(span)) {
                    return;
                }

                placedSpans.add(span);

                if (span.parent !== undefined) {
                    placeSpan(span.parent);
                }

                let isInserted = false;
                for (let rowIndex = (span.parent?.rowIndex ?? -1) + 1; rowIndex < this.spansByRow.length; rowIndex++) {
                    const rowSpans = this.spansByRow[rowIndex];
                    if (rowSpans[rowSpans.length - 1].adjustedEndTimeMs > span.adjustedStartTimeMs) {
                        continue;
                    }

                    span.rowIndex = rowIndex;
                    rowSpans.push(span);
                    isInserted = true;
                    break;
                }

                if (!isInserted) {
                    span.rowIndex = this.spansByRow.length;
                    this.spansByRow.push([span]);
                }

                span.absolutePixelPositionY = this.spanRowOffset * span.rowIndex;
            };

            for (const span of this.filteredSpans) {
                placeSpan(span);
            }
        }
    }

    private updateSpanColors() {
        let spanColorIndex = 0;
        const spanColorValues = new Map<unknown, string>();
        for (const span of this.spans) {
            const spanColorValue = span.attributes[this.spanColorSelector];
            let spanColor = spanColorValues.get(spanColorValue);
            if (spanColor === undefined) {
                spanColor = this.spanBackgroundColors[spanColorIndex] ?? "black";
                spanColorValues.set(spanColorValue, spanColor);
                spanColorIndex++;
            }

            span.color = spanColor;
        }
    }

    private render() {
        this.canvasContext.clearRect(0, 0, this.canvasElement.width, this.canvasElement.height);

        // This gets unset with resizes etc, so just make sure it's always applied
        this.canvasContext.font = `${this.fontSize}px monospace`;
        this.canvasContext.textBaseline = "middle";

        const minChildTimeShadingPixelWidth = MIN_CHILD_TIME_SHADING_CSS_PIXELS * devicePixelRatioCache;

        for (const span of this.filteredSpans) {
            if (
                // Off screen to the left
                span.absolutePixelPositionX + span.pixelWidth + this.left < 0
                // Off screen to the right
                || span.absolutePixelPositionX + this.left > this.canvasElement.width
                // Off screen to the top
                || span.absolutePixelPositionY + this.spanHeightTotal + this.top < 0
                // Off screen to the bottom
                || span.absolutePixelPositionY + this.top > this.canvasElement.height) {
                continue;
            }

            const isHot = span === this.hotSpan;
            const isSelected = span === this.selectedSpan;
            const isParent =
                this.hotSpan === undefined
                    ? this.selectedSpansParents.has(span)
                    : this.hotSpansParents.has(span);

            this.canvasContext.fillStyle = span.color;
            this.renderSpanBackground(span);

            if (this.highlightSelfTime && span.children.length > 0 && span.pixelWidth >= minChildTimeShadingPixelWidth) {
                this.canvasContext.fillStyle = this.spanChildTimeOverlayColor;
                this.renderSpanChildTime(span);
            }

            if (span.statusCode === StatusCode.Error) {
                this.canvasContext.fillStyle = this.spanErrorOverlayColor;
                this.renderSpanBackground(span);
            }

            if (isParent) {
                this.canvasContext.fillStyle = this.spanParentOverlayColor;
                this.renderSpanBackground(span);
            }

            switch (span.kind) {
                case SpanKind.Client:
                case SpanKind.Producer:
                    {
                        const left = this.getSpanLeft(span);
                        const bottom = this.getSpanTop(span) + this.spanHeightInner + this.spanBorderWidth;

                        this.canvasContext.beginPath();
                        this.canvasContext.moveTo(left, bottom)
                        this.canvasContext.lineTo(left + span.pixelWidth - this.spanBorderWidth, bottom);

                        this.canvasContext.strokeStyle = this.spanTransitionBorderColor;
                        this.canvasContext.lineWidth = this.spanBorderWidth;
                        this.canvasContext.stroke();

                        break;
                    }
                case SpanKind.Server:
                case SpanKind.Consumer:
                    {
                        const left = this.getSpanLeft(span);
                        const top = this.getSpanTop(span);

                        this.canvasContext.beginPath();
                        this.canvasContext.moveTo(left, top)
                        this.canvasContext.lineTo(left + span.pixelWidth - this.spanBorderWidth, top);

                        this.canvasContext.strokeStyle = this.spanTransitionBorderColor;
                        this.canvasContext.lineWidth = this.spanBorderWidth;
                        this.canvasContext.stroke();

                        break;
                    }
            }

            if (isHot || isSelected) {
                this.canvasContext.strokeStyle =
                    isHot
                        ? this.spanHotBorderColor
                        : this.spanActiveBorderColor;

                this.canvasContext.lineWidth = this.spanBorderWidth;
                this.canvasContext.strokeRect(
                    this.left + span.absolutePixelPositionX,
                    this.top + span.absolutePixelPositionY,
                    span.pixelWidth,
                    this.spanHeightTotal
                );
            }

            if (span.pixelWidth > this.characterPixelWidth) {
                const absoluteTextLeft = this.left + Math.round(span.absolutePixelPositionX + this.spanInnerPadding + this.spanBorderWidth);
                const absoluteTextWidth = span.pixelWidth - (this.spanBorderWidth * 2) - (this.spanInnerPadding * 2);
                const effectiveTextLeft = Math.max(0, absoluteTextLeft);
                const effectiveTextWidth = Math.min(this.canvasElement.width, this.canvasElement.width - absoluteTextLeft, absoluteTextWidth - (effectiveTextLeft - absoluteTextLeft), absoluteTextWidth);

                this.canvasContext.fillStyle = this.spanTextColor;
                this.canvasContext.fillText(
                    this.fitString(span.name, effectiveTextWidth),
                    effectiveTextLeft,
                    this.top + Math.round(span.absolutePixelPositionY + (this.spanHeightTotal / 2)) + 2,
                    effectiveTextWidth
                );

                const durationTextWidth = (this.characterPixelWidth * span.durationText.length);
                if ((this.characterPixelWidth * span.name.length) + durationTextWidth + 1 < effectiveTextWidth) {
                    this.canvasContext.fillText(
                        span.durationText,
                        (effectiveTextLeft + effectiveTextWidth) - durationTextWidth,
                        this.top + Math.round(span.absolutePixelPositionY + (this.spanHeightTotal / 2)) + 2,
                        durationTextWidth
                    );
                }
            }
        }

        // Shaded under the time line, which is cleared and redrawn next, so the axis stays readable.
        if (this.zoomSelection !== undefined) {
            const left = Math.min(this.zoomSelection.startX, this.zoomSelection.endX);
            const right = Math.max(this.zoomSelection.startX, this.zoomSelection.endX);

            this.canvasContext.fillStyle = this.zoomSelectionShadeColor;
            this.canvasContext.fillRect(0, 0, left, this.canvasElement.height);
            this.canvasContext.fillRect(right, 0, this.canvasElement.width - right, this.canvasElement.height);
        }

        this.canvasContext.clearRect(0, 0, this.canvasElement.width, this.timeLineHeight);
        this.canvasContext.fillStyle = this.timeOffsetTextColor;

        const segmentWidth = this.characterPixelWidth * 20;
        const timeSegments = this.canvasElement.width / segmentWidth;
        const msToPixels = (this.canvasElement.width / this.durationMs) * this.zoomRatio;
        const timeWindowMs = this.canvasElement.width / msToPixels;

        const getTimeText = (timeMs: number) => formatTimeOffset(timeMs, timeWindowMs);

        for (let segmentIndex = 0; segmentIndex < timeSegments; segmentIndex++) {
            const left = Math.round(segmentIndex * segmentWidth);
            const timeMs = (left - this.left) / msToPixels;
            this.canvasContext.fillRect(left, 0, 1, this.timeLineHeight);

            this.canvasContext.fillText(getTimeText(timeMs), segmentIndex * segmentWidth + 3, this.timeLineHeight / 2);
        }

        if (this.pointerX >= 0) {
            // Time line indicator
            this.canvasContext.fillStyle = this.timeLineColor;
            this.canvasContext.fillRect(this.pointerX, 0, 1, this.canvasElement.height);

            // Time text
            const timeText = getTimeText((this.pointerX - this.left) / msToPixels);

            const timeTextWidth = (timeText.length + 2) * this.characterPixelWidth;
            const timeTextLeft = this.getHoverLabelLeft(this.pointerX, timeTextWidth);

            this.canvasContext.fillStyle = this.hoverTextBackgroundColor;
            this.canvasContext.textBaseline = "top";
            this.canvasContext.fillRect(timeTextLeft, 0, timeTextWidth, this.fontSize);

            this.canvasContext.fillStyle = this.hoverTextColor;
            this.canvasContext.fillText(
                timeText,
                timeTextLeft + this.characterPixelWidth - 1,
                0
            );

            if (this.hotSpan !== undefined) {
                this.renderTooltip(getSpanTooltipLines(this.hotSpan), this.pointerX, this.pointerY);
            }
        }

        if (this.zoomSelection !== undefined) {
            this.renderZoomSelection(this.zoomSelection, msToPixels);
        }
    }

    /** The edges and the tooltip. The shade outside the edges goes on earlier, under the time line. */
    private renderZoomSelection(selection: ZoomSelection, msToPixels: number) {
        const left = Math.min(selection.startX, selection.endX);
        const right = Math.max(selection.startX, selection.endX);
        const borderWidth = Math.max(1, Math.round(devicePixelRatioCache));

        this.canvasContext.fillStyle = this.zoomSelectionBorderColor;
        this.canvasContext.fillRect(left, 0, borderWidth, this.canvasElement.height);
        this.canvasContext.fillRect(right - borderWidth, 0, borderWidth, this.canvasElement.height);

        // A release this narrow doesn't zoom.
        if (right - left < MIN_ZOOM_SELECTION_CSS_PIXELS * devicePixelRatioCache) {
            return;
        }

        // What the release will show, which the zoom limit can widen about the centre.
        const centreMs = (((left + right) / 2) - this.left) / msToPixels;
        const windowMs = Math.max((right - left) / msToPixels, this.durationMs / this.maxZoomRatio);
        const startMs = centreMs - (windowMs / 2);
        const endMs = centreMs + (windowMs / 2);

        this.renderTooltip(
            [
                "Zoom to",
                `${formatTimeOffset(startMs, windowMs)} → ${formatTimeOffset(endMs, windowMs)}`,
                formatDuration(windowMs),
            ],
            selection.endX,
            selection.pointerY
        );
    }

    /** One background per line, starting two lines down so the pointer doesn't cover the first. */
    private renderTooltip(lines: string[], pointerX: number, pointerY: number) {
        const padding = this.spanInnerPadding * 2;
        const itemHeight = this.fontSize + padding;

        const lineWidths = lines.map(line => ((line.length + 2) * this.characterPixelWidth) + padding);

        // Placed by the widest line and flipped as a block, so the lines never end up either side of the pointer.
        const isFlipped = this.getHoverLabelLeft(pointerX, Math.max(...lineWidths)) < pointerX;

        this.canvasContext.textBaseline = "top";

        for (const [index, line] of lines.entries()) {
            const top = pointerY + (itemHeight * (index + 2));
            const width = lineWidths[index]!;
            const left = isFlipped ? pointerX - 1 - width : pointerX + 1;

            this.canvasContext.fillStyle = this.hoverTextBackgroundColor;
            this.canvasContext.fillRect(left, top, width, itemHeight);

            this.canvasContext.fillStyle = this.hoverTextColor;
            this.canvasContext.fillText(line, left + this.characterPixelWidth - 1, top + this.spanInnerPadding);
        }
    }

    /** Just right of the pointer, or just left of it when the label would run off the canvas. */
    private getHoverLabelLeft(pointerX: number, width: number): number {
        return pointerX + 1 + width > this.canvasElement.width
            ? pointerX - 1 - width
            : pointerX + 1;
    }

    private renderSpanBackground(span: SpanItem) {
        this.canvasContext.fillRect(
            this.getSpanLeft(span),
            this.getSpanTop(span),
            span.pixelWidth - (this.spanBorderWidth * 2) + 2,
            this.spanHeightInner + 2
        );
    }

    /**
     * Shades the stretches a span's children cover, which leaves its self time standing out.
     * Stretches less than a pixel apart are drawn as one, 
     * so a span costs no more draws than it is pixels wide.
     */
    private renderSpanChildTime(span: SpanItem) {
        const coverage = getChildCoverage(span);

        if (coverage.length === 0) {
            return;
        }

        const backgroundLeft = this.getSpanLeft(span);
        const backgroundRight = backgroundLeft + span.pixelWidth - (this.spanBorderWidth * 2) + 2;
        const top = this.getSpanTop(span);
        const height = this.spanHeightInner + 2;

        const spanLeft = this.left + span.absolutePixelPositionX;
        const startMs = span.adjustedStartTimeMs;
        const pixelsPerMs = span.pixelWidth / (span.adjustedEndTimeMs - startMs);

        const fill = (left: number, right: number) => {
            left = Math.max(left, backgroundLeft, 0);
            right = Math.min(right, backgroundRight, this.canvasElement.width);

            if (right > left) {
                this.canvasContext.fillRect(left, top, right - left, height);
            }
        };

        let left = spanLeft + ((coverage[0]! - startMs) * pixelsPerMs);
        let right = spanLeft + ((coverage[1]! - startMs) * pixelsPerMs);

        for (let index = 2; index < coverage.length && left < this.canvasElement.width; index += 2) {
            const nextLeft = spanLeft + ((coverage[index]! - startMs) * pixelsPerMs);
            const nextRight = spanLeft + ((coverage[index + 1]! - startMs) * pixelsPerMs);

            if (nextLeft - right < 1) {
                right = nextRight;
                continue;
            }

            fill(left, right);

            left = nextLeft;
            right = nextRight;
        }

        fill(left, right);
    }

    private getSpanTop(span: SpanItem): number {
        return this.top + span.absolutePixelPositionY + this.spanBorderWidth - 1;
    }

    private getSpanLeft(span: SpanItem): number {
        return this.left + span.absolutePixelPositionX + this.spanBorderWidth - 1;
    }

    /**
     * Works out which clock each span was timed against. Redo this whenever the attributes naming a
     * clock change, since the offsets are then answering a different question.
     */
    private updateClockGroups() {
        for (const span of this.spans) {
            // The attribute name is part of the key, so a fallback can't collide with a real instance id.
            let clockGroup = "";

            for (const attributeName of this.clockGroupAttributeNames) {
                const value = span.attributes[attributeName];

                if (value !== undefined) {
                    clockGroup = attributeName + "=" + value;
                    break;
                }
            }

            span.clockGroup = clockGroup;
        }

        this.clockOffsetsByGroup = undefined;
    }

    /**
     * Applies the clock offsets, or takes them back off, and re-derives everything keyed off span times.
     */
    private updateSpanTimes() {
        // Solved on demand, so a trace nobody adjusts never pays for it.
        const offsets = this.adjustClockSkew
            ? this.clockOffsetsByGroup ??= solveClockOffsets(this.spans)
            : undefined;

        for (const span of this.spans) {
            const offsetMs = offsets?.get(span.clockGroup) ?? 0;

            span.adjustedStartTimeMs = span.startTimeMs + offsetMs;
            span.adjustedEndTimeMs = span.endTimeMs + offsetMs;
        }

        // Spans do share a start time, and a sort is only stable against the order already there, so
        // without the tiebreak a resort would arrange those ties differently to a first load.
        this.spans.sort((a, b) =>
            (a.adjustedStartTimeMs - b.adjustedStartTimeMs) || (a.sourceIndex - b.sourceIndex)
        );

        // Children are held in start order so that earlierSibling means what it says, and an offset
        // that moves one sibling past another changes that order.
        for (const span of this.spans) {
            span.children.length = 0;
            span.earlierSibling = undefined;
            span.selfTimeText = undefined;
            span.childCoverageMs = undefined;
        }

        let startMs = Number.MAX_VALUE;
        let endMs = Number.MIN_VALUE;

        for (const span of this.spans) {
            if (span.adjustedStartTimeMs < startMs) {
                startMs = span.adjustedStartTimeMs;
            }

            if (span.adjustedEndTimeMs > endMs) {
                endMs = span.adjustedEndTimeMs;
            }

            if (span.parent === undefined) {
                continue;
            }

            span.earlierSibling = span.parent.children[span.parent.children.length - 1];
            span.parent.children.push(span);
        }

        this.startMs = startMs;
        this.durationMs = endMs - startMs;
    }

    private updateSpanLocations() {
        const msToPixels = (this.canvasElement.width / this.durationMs) * this.zoomRatio;

        for (const span of this.filteredSpans) {
            span.absolutePixelPositionX = (span.adjustedStartTimeMs - this.startMs) * msToPixels;
            span.pixelWidth = (span.adjustedEndTimeMs - span.adjustedStartTimeMs) * msToPixels;
        }
    }

    private fitString(value: string, maxPixelWidth: number) {
        const maxCharacters = Math.round(maxPixelWidth / this.characterPixelWidth);

        if (maxCharacters <= 1) {
            return '';
        }

        if (value.length > maxCharacters) {
            return value.substring(0, maxCharacters) + '…';
        }

        return value;
    }

    public dispose() {
        this.canvasElement.removeEventListener("pointermove", this.canvasElement_pointermove);
        this.canvasElement.removeEventListener("pointerdown", this.canvasElement_pointerdown);
        this.canvasElement.removeEventListener("pointerup", this.canvasElement_pointerup);
        this.canvasElement.removeEventListener("pointercancel", this.canvasElement_pointerup);
        this.canvasElement.removeEventListener("dblclick", this.canvasElement_dblclick);
        this.canvasElement.removeEventListener("pointerout", this.canvasElement_pointerout);
        this.canvasElement.removeEventListener("wheel", this.canvasElement_wheel);
        this.canvasElement.removeEventListener("lostpointercapture", this.canvasElement_lostpointercapture);
        window.removeEventListener("keydown", this.window_keydown);
        window.removeEventListener("keyup", this.window_keyup);

        this.stopViewAnimation();
        this.resizeObserver.disconnect();
        this.devicePixelRatioQuery?.removeEventListener("change", this.devicePixelRatio_changed);
    }
}

/**
 * The view part way from one to another. Zoom is interpolated geometrically, about the one content
 * position that sits at the same screen x in both views, so everything on screen moves steadily one way.
 * Interpolating left linearly against a geometric zoom swings the target off screen and back.
 */
function interpolateView(from: ViewState, to: ViewState, canvasWidth: number, progress: number): ViewState {
    const top = from.top + ((to.top - from.top) * progress);
    const zoomChange = to.zoomRatio / from.zoomRatio;

    // With no change of zoom there is no fixed point, only a pan.
    if (Math.abs(zoomChange - 1) < 1e-9) {
        return { zoomRatio: to.zoomRatio, left: from.left + ((to.left - from.left) * progress), top };
    }

    const fixedContentPosition = (from.left - to.left) / (canvasWidth * (to.zoomRatio - from.zoomRatio));
    const fixedX = from.left + (fixedContentPosition * canvasWidth * from.zoomRatio);
    const zoomRatio = from.zoomRatio * (zoomChange ** progress);

    return { zoomRatio, left: fixedX - (fixedContentPosition * canvasWidth * zoomRatio), top };
}

function easeOutCubic(progress: number): number {
    return 1 - ((1 - progress) ** 3);
}

/** A time on the axis, in the unit that suits the width of the window it sits in rather than its own size. */
function formatTimeOffset(timeMs: number, timeWindowMs: number): string {
    return timeMs === 0
        ? "0"
        : timeWindowMs < 0.0001
            ? +(timeMs * 1000000).toFixed(3) + "ns"
            : timeWindowMs < 1
                ? +(timeMs * 1000).toFixed(3) + "µs"
                : timeWindowMs <= 1000
                    ? +timeMs.toFixed(3) + "ms"
                    : +(timeMs / 1000).toFixed(3) + "s";
}

/** A span without children leaves out its self time, which could only repeat the total. */
function getSpanTooltipLines(span: SpanItem): string[] {
    const lines = [span.name, `Total: ${span.durationText}`];

    if (span.children.length > 0) {
        lines.push(`Self: ${getSelfTimeText(span)}`);
    }

    return lines;
}

function* getSpansDepthFirst(span: SpanItem): Generator<SpanItem, void, unknown> {
    yield span;

    for (const child of span.children) {
        yield* getSpansDepthFirst(child);
    }
}

/**
 * Separate processes don't share a clock, so a child's recorded start can land before its parent's.
 * Taking each clock to be off by a constant turns that into one constraint per parent-child edge
 * crossing two clocks - offset[child] - offset[parent] >= parentStart - childStart - and relaxing them
 * to a fixpoint is Bellman-Ford. Constraints that contradict each other run out of passes still
 * unsatisfied, which is why row placement can't assume this worked.
 */
function solveClockOffsets(spans: SpanItem[]): Map<string, number> {
    const offsets = new Map<string, number>();

    for (const span of spans) {
        if (!offsets.has(span.clockGroup)) {
            offsets.set(span.clockGroup, 0);
        }
    }

    if (offsets.size < 2) {
        return offsets;
    }

    // Keyed parent group, then child group; a single string key would need a separator that no
    // attribute value can contain.
    const constraintsByParentGroup = new Map<string, Map<string, number>>();

    for (const span of spans) {
        if (span.parent === undefined) {
            continue;
        }

        const parentGroup = span.parent.clockGroup;
        const childGroup = span.clockGroup;

        if (parentGroup === childGroup) {
            continue;
        }

        let constraints = constraintsByParentGroup.get(parentGroup);

        if (constraints === undefined) {
            constraints = new Map<string, number>();
            constraintsByParentGroup.set(parentGroup, constraints);
        }

        // The tightest edge between two clocks is the one that has to be satisfied.
        const minimumOffsetMs = span.parent.startTimeMs - span.startTimeMs;
        const existingMs = constraints.get(childGroup);

        if (existingMs === undefined || minimumOffsetMs > existingMs) {
            constraints.set(childGroup, minimumOffsetMs);
        }
    }

    for (let pass = 0; pass < offsets.size; pass++) {
        let isChanged = false;

        for (const [parentGroup, constraints] of constraintsByParentGroup) {
            for (const [childGroup, minimumOffsetMs] of constraints) {
                const requiredMs = offsets.get(parentGroup)! + minimumOffsetMs;

                if (requiredMs > offsets.get(childGroup)!) {
                    offsets.set(childGroup, requiredMs);
                    isChanged = true;
                }
            }
        }

        if (!isChanged) {
            break;
        }
    }

    // Only the differences carry meaning, so rebase them to keep every span at or after where it was.
    // Spread into Math.min instead of this and a trace with a lot of clocks in it overflows the stack.
    let smallestOffsetMs = Number.MAX_VALUE;

    for (const offsetMs of offsets.values()) {
        if (offsetMs < smallestOffsetMs) {
            smallestOffsetMs = offsetMs;
        }
    }

    for (const [group, offsetMs] of offsets) {
        offsets.set(group, offsetMs - smallestOffsetMs);
    }

    return offsets;
}

/** Commas, but not the ones inside rgb() and friends. */
function splitList(value: string): string[] {
    const items: string[] = [];
    let depth = 0;
    let start = 0;

    for (let index = 0; index < value.length; index++) {
        const character = value[index];

        if (character === "(") {
            depth++;
        } else if (character === ")") {
            depth--;
        } else if (character === "," && depth === 0) {
            items.push(value.slice(start, index));
            start = index + 1;
        }
    }

    items.push(value.slice(start));

    return items.map(i => i.trim()).filter(i => i.length > 0);
}

function isSameSet(a: Set<string>, b: Set<string>): boolean {
    if (a.size !== b.size) {
        return false;
    }

    for (const value of a) {
        if (!b.has(value)) {
            return false;
        }
    }

    return true;
}

function populateParents(parents: Set<SpanItem>, span: SpanItem): void {
    parents.clear();

    let current = span.parent;
    while (current != undefined) {
        parents.add(current);
        current = current.parent;
    }
}

/** A shift+drag in progress, in canvas device pixels. */
interface ZoomSelection {
    readonly pointerId: number;
    readonly startX: number;
    endX: number;
    pointerY: number;
}

interface ViewState {
    readonly zoomRatio: number;
    readonly left: number;
    readonly top: number;
}

interface ViewAnimation {
    from: ViewState;
    to: ViewState;
    readonly startTimeMs: number;
    readonly durationMs: number;
    frameId: number;
}
