import { formatAttributeValue, formatDuration } from "./localValueFormatting.ts";
import { Minimap, type MinimapArea, type MinimapSelection } from "./minimap.ts";
import { ScrollBars } from "./scrollBars.ts";
import { getChildCoverage, getSelfTimeText } from "./selfTime.ts";
import { type SpanColorGroup, type SpanData, type SpanItem, SpanKind, StatusCode } from "./types.ts";
import { DEFAULT_SPAN_GROUPING, SpanGrouping, type TraceViewOptions } from "./urlState.ts";

// Reading window.devicePixelRatio is slow, so the ratio is cached here.
// devicePixelRatio_changed refreshes the cache when the ratio changes.
let devicePixelRatioCache = window.devicePixelRatio;

const DEFAULT_FONT_SIZE = 14;

/**
 * How many blocks of spans can be nested inside each other, when blocks keep their overrunning spans.
 * Each level is a recursive call that copies its rows into the level above.
 * Without a limit, a long chain of overrunning spans would overflow the stack.
 */
const MAX_BLOCK_DEPTH = 100;

const DEFAULT_FONT_FAMILY = "monospace";

/*
 * The CSS property that tells the renderer when color-scheme changes, so that it can read the colours again.
 * The browser has no event for a change of color-scheme.
 * Instead, styles.ts sets this property on the canvas to a light-dark() pair, with a transition.
 * A change of color-scheme changes the property's value, so the canvas gets a transitionend event.
 * The property is safe to use because it draws nothing outside a multi-column layout.
 */
const COLOR_SCHEME_PROBE_PROPERTY = "column-rule-color";

// The attributes that identify a span's clock, most specific first.
// One service can run as several instances, and each instance has its own clock.
// These are the OpenTelemetry names, but what identifies a clock is up to the exporter.
const DEFAULT_CLOCK_GROUP_ATTRIBUTE_NAMES = ["service.instance.id", "service.name"];

// The narrowest shift+drag that zooms.
// A shift+click that barely moved would otherwise zoom to a sliver.
const MIN_ZOOM_SELECTION_CSS_PIXELS = 4;

// The narrowest span whose self time is shaded, because narrower shading can't be made out.
// Zoomed out, most spans of a big trace are narrower than this,
// so the limit also skips most of the shading work.
const MIN_CHILD_TIME_SHADING_CSS_PIXELS = 3;

// The narrowest time window that the view can zoom to.
// Span times are epoch milliseconds in a double, so they resolve to a fraction of a microsecond.
// Zoomed in further, what moves on screen is rounding rather than timing.
const MIN_VISIBLE_WINDOW_MS = 0.001;

// The narrowest spacing between ticks on the time line, which has to fit a tick's label.
const MIN_TICK_SPACING_CHARACTERS = 14;

const VIEW_ANIMATION_DURATION_MS = 200;

// Shorter than other view animations, because wheel ticks come in runs.
// Each tick restarts the animation, so a full-length animation would trail behind the wheel.
const WHEEL_ANIMATION_DURATION_MS = VIEW_ANIMATION_DURATION_MS / 2;

export class TraceRenderer {

    private readonly canvasElement: HTMLCanvasElement;
    private readonly canvasContext: CanvasRenderingContext2D;
    private readonly resizeObserver: ResizeObserver;

    /**
     * The canvas box in whole device pixels, as the last resize callback measured it.
     * Undefined when no resize callback has measured the current box.
     * On a browser that can't measure the device pixel content box, these are always undefined.
     * resizeCanvas rounds the CSS size instead while they are undefined.
     */
    private observedDevicePixelWidth?: number;
    private observedDevicePixelHeight?: number;

    private characterPixelWidth = 1;

    /** The canvas font, set during construction to allow style overrides. */
    private font = "";

    /*
     * Pixel sizes derived from the font size and the device pixel ratio.
     * updateMetrics recalculates all of them.
     */
    private fontSize = DEFAULT_FONT_SIZE;
    private spanInnerPadding = 0;
    private spanHeightInner = 0;
    private spanBorderWidth = 0;
    private spanHeightTotal = 0;
    private spanRowOffset = 0;
    private timeLineHeight = 0;

    private fontFamily = DEFAULT_FONT_FAMILY;
    private baseFontSize = DEFAULT_FONT_SIZE;

    /**
     * The canvas element's CSS font size, in CSS pixels.
     * The minimap is sized from this font size, not from baseFontSize.
     */
    private elementFontSize = DEFAULT_FONT_SIZE;

    private spans: SpanItem[] = [];
    private filteredSpans: SpanItem[] = [];
    private spansByRow: SpanItem[][] = [];

    private startMs = 0;
    private durationMs = 0;

    private zoomRatio = 1;
    private top = 0;
    private left = 0;

    private isPanning = false;
    private pointerX = -1;
    private pointerY = -1;

    /**
     * Where the pointer was when a pan last moved the view.
     * pointerX and pointerY are reset when the pointer leaves the canvas,
     * so panning from them would make the next move jump.
     */
    private panPointerX = 0;
    private panPointerY = 0;

    private viewAnimation?: ViewAnimation;

    private zoomSelection?: ZoomSelection;

    private readonly scrollBars: ScrollBars;
    private readonly minimap: Minimap;

    private hotSpan?: SpanItem;

    /**
     * The id of the selected span. The trace might not have a span with this id yet.
     * A SpanItem kept here would go stale, because setSpans replaces every SpanItem.
     */
    private selectedSpanId?: string;

    private activeSpanChangedCallback?: (span?: SpanItem) => void;
    private selectedSpanChangedCallback?: (span?: SpanItem) => void;
    private dragEndedCallback?: () => void;
    private spanColorGroupsChangedCallback?: (groups: readonly SpanColorGroup[]) => void;
    private lastReportedActiveSpan?: SpanItem;

    private spansById = new Map<string, SpanItem>();
    private devicePixelRatioQuery?: MediaQueryList;

    private spanColorSelector = "";
    private hiddenSpanNames = new Set<string>();
    private hiddenSpanIds = new Set<string>();
    private spanGrouping: SpanGrouping = DEFAULT_SPAN_GROUPING;
    private adjustClockSkew = false;
    private highlightSelfTime = false;
    private clockGroupAttributeNames = DEFAULT_CLOCK_GROUP_ATTRIBUTE_NAMES;

    /**
     * The offset to add to the times of each clock's spans, keyed by SpanItem.clockGroup.
     * Undefined until the offsets are solved.
     */
    private clockOffsetsByGroup?: Map<string, number>;

    public constructor(canvasElement: HTMLCanvasElement) {
        this.canvasElement = canvasElement;
        this.canvasContext = canvasElement.getContext("2d")!;

        this.scrollBars = new ScrollBars(canvasElement, () => ({
            left: this.left,
            top: this.top,
            contentWidth: this.canvasElement.width * this.zoomRatio,
            contentHeight: this.contentHeight,
            viewportTop: this.timeLineHeight,
        }));

        this.minimap = new Minimap(canvasElement, {
            getContent: () => {
                const selectedSpan = this.selectedSpan;

                return {
                    spansByRow: this.spansByRow,
                    startMs: this.startMs,
                    durationMs: this.durationMs,
                    aspectRatio: this.canvasElement.width / this.contentHeight,
                    selectedSpan:
                        selectedSpan !== undefined
                        && this.spansByRow[selectedSpan.rowIndex]?.includes(selectedSpan)
                            ? selectedSpan
                            : undefined,
                };
            },
            getVisibleArea: () => this.getVisibleArea({
                zoomRatio: this.zoomRatio,
                left: this.left,
                top: this.top,
            }),
            getSelectionArea: selection =>
                this.getVisibleArea(this.getMinimapSelectionView(selection)),
            centreOn: (x, y) => {
                // Centring sets the view's position, and a running animation would overwrite it.
                this.stopViewAnimation();

                const { left, top } = this.getViewCentredOn(x, y, this.zoomRatio);
                this.left = left;
                this.top = top;

                this.render();
            },
            zoomToSelection: selection =>
                this.animateViewTo(this.getMinimapSelectionView(selection)),
            render: () => this.render(),
            dragEnded: () => this.finishDrag(),
        });

        canvasElement.addEventListener("pointermove", this.canvasElement_pointermove);
        canvasElement.addEventListener("pointerdown", this.canvasElement_pointerdown);
        canvasElement.addEventListener("pointerup", this.canvasElement_pointerup);
        canvasElement.addEventListener("pointercancel", this.canvasElement_pointerup);
        canvasElement.addEventListener("dblclick", this.canvasElement_dblclick);
        canvasElement.addEventListener("pointerout", this.canvasElement_pointerout);
        canvasElement.addEventListener("wheel", this.canvasElement_wheel);
        canvasElement.addEventListener("lostpointercapture", this.canvasElement_lostpointercapture);
        canvasElement.addEventListener("transitionend", this.canvasElement_transitionend);

        this.resizeObserver = new ResizeObserver(this.canvasElement_resized);

        try {
            this.resizeObserver.observe(canvasElement, { box: "device-pixel-content-box" });
        } catch {
            // A browser that can't observe the device pixel content box throws here.
            // The canvas is then left unobserved, so observe the CSS content box instead.
            this.resizeObserver.observe(canvasElement);
        }

        this.reloadStyle();

        this.top = this.timeLineHeight;

        this.resizeCanvas();
        this.watchDevicePixelRatio();
    }

    public spanErrorOverlayColor = "#B42A2CE6";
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

    public timeGridColor = "#FFFFFF12";

    /** The colour of every group that is left over once all of spanBackgroundColors are taken. */
    public spanOtherColor = "#4A5058";

    public spanBackgroundColors = [
        "#2266A4",
        "#4A7A38",
        "#693D9C",
        "#09766D",
        "#934E1E",
        "#353D9A",
        "#86700A",
        "#A84482",
        "#2E8097",
        "#2C5F3C",
        "#9A5BA4",
        "#785214",
        "#5C6B7A",
        "#005C86",
        "#59610F",
    ];

    /**
     * Reads the colours and the font from CSS custom properties on the canvas.
     * A canvas takes no CSS, so the properties are read here and applied while drawing.
     */
    public reloadStyle() {
        const computed = getComputedStyle(this.canvasElement);

        const readRaw = (name: string, fallback: string) => {
            const value = computed.getPropertyValue(name).trim();
            return value.length > 0 ? value : fallback;
        };

        const inlineColor = this.canvasElement.style.color;

        /*
         * Resolves a CSS colour to one that a canvas can draw with.
         * The browser returns a custom property as plain text, so a light-dark() pair arrives unresolved,
         * and a canvas rejects light-dark().
         * Setting the text as the element's own color makes the browser pick the side for its color-scheme.
         * Text that isn't a colour is returned unchanged.
         */
        const resolveColor = (value: string) => {
            if (!CSS.supports("color", value)) {
                return value;
            }

            this.canvasElement.style.color = value;
            return computed.color;
        };

        const read = (name: string, fallback: string) => resolveColor(readRaw(name, fallback));

        this.spanErrorOverlayColor =
            read("--neko-trace-span-error-overlay-color", this.spanErrorOverlayColor);
        this.spanParentOverlayColor =
            read("--neko-trace-span-parent-overlay-color", this.spanParentOverlayColor);
        this.spanChildTimeOverlayColor =
            read("--neko-trace-span-child-time-overlay-color", this.spanChildTimeOverlayColor);
        this.spanActiveBorderColor =
            read("--neko-trace-span-active-border-color", this.spanActiveBorderColor);
        this.spanHotBorderColor =
            read("--neko-trace-span-hot-border-color", this.spanHotBorderColor);
        this.spanTransitionBorderColor =
            read("--neko-trace-span-transition-border-color", this.spanTransitionBorderColor);
        this.spanTextColor =
            read("--neko-trace-span-text-color", this.spanTextColor);
        this.timeOffsetTextColor =
            read("--neko-trace-time-offset-text-color", this.timeOffsetTextColor);
        this.timeLineColor =
            read("--neko-trace-time-line-color", this.timeLineColor);
        this.timeGridColor =
            read("--neko-trace-time-grid-color", this.timeGridColor);
        this.spanOtherColor =
            read("--neko-trace-span-other-color", this.spanOtherColor);
        this.hoverTextBackgroundColor =
            read("--neko-trace-hover-text-background-color", this.hoverTextBackgroundColor);
        this.hoverTextColor =
            read("--neko-trace-hover-text-color", this.hoverTextColor);
        this.zoomSelectionShadeColor =
            read("--neko-trace-zoom-selection-shade-color", this.zoomSelectionShadeColor);
        this.zoomSelectionBorderColor =
            read("--neko-trace-zoom-selection-border-color", this.zoomSelectionBorderColor);
        this.scrollBars.color =
            read("--neko-trace-scroll-bar-color", this.scrollBars.color);
        this.scrollBars.hotColor =
            read("--neko-trace-scroll-bar-hot-color", this.scrollBars.hotColor);
        this.minimap.borderColor =
            read("--neko-trace-minimap-border-color", this.minimap.borderColor);
        this.minimap.shadeColor =
            read("--neko-trace-minimap-shade-color", this.minimap.shadeColor);
        this.minimap.viewBorderColor =
            read("--neko-trace-minimap-view-border-color", this.minimap.viewBorderColor);
        this.minimap.errorOverlayColor = this.spanErrorOverlayColor;
        this.minimap.selectedSpanBorderColor = this.spanActiveBorderColor;

        const palette = splitList(readRaw("--neko-trace-span-colors", "")).map(resolveColor);

        this.canvasElement.style.color = inlineColor;

        if (palette.length > 0) {
            this.spanBackgroundColors = palette;
        }

        this.elementFontSize = Number.parseFloat(computed.fontSize) || DEFAULT_FONT_SIZE;
        this.fontFamily = readRaw("--neko-trace-font-family", DEFAULT_FONT_FAMILY);

        const fontSize = Number.parseFloat(readRaw("--neko-trace-font-size", ""));
        this.baseFontSize = Number.isFinite(fontSize) && fontSize > 0
            ? fontSize
            : DEFAULT_FONT_SIZE;

        this.restyle();
    }

    /**
     * Recalculates everything that depends on the font size and the palette.
     * Row heights depend on the font size, so the spans are arranged again, not only redrawn.
     */
    private restyle() {
        this.updateMetrics();
        this.updateSpanColors();
        this.arrangeSpans();
        this.updateSpanLocations();
        this.render();
    }

    /** Recalculates every pixel size, and the character width that fitString measures text in. */
    private updateMetrics() {
        this.fontSize = Math.round(this.baseFontSize * devicePixelRatioCache);
        this.spanInnerPadding = Math.round(this.fontSize * 0.3);
        this.spanHeightInner = Math.round(this.fontSize + (this.spanInnerPadding * 2));
        this.spanBorderWidth = Math.round(2 * devicePixelRatioCache);
        this.spanHeightTotal = this.spanHeightInner + (this.spanBorderWidth * 2);
        this.spanRowOffset = this.spanHeightTotal;
        this.timeLineHeight = this.fontSize + this.spanInnerPadding;
        this.scrollBars.updateMetrics(devicePixelRatioCache);
        this.minimap.updateMetrics(devicePixelRatioCache, this.elementFontSize);

        this.font = `${this.fontSize}px ${this.fontFamily}`;
        this.canvasContext.font = this.font;
        this.characterPixelWidth = this.canvasContext.measureText("L").width || 1;
    }

    /**
     * Sizes the canvas backing store to the box that CSS gave the canvas.
     * Returns true if the size changed.
     * This never sets the CSS size, because that would trigger a resize callback,
     * and the callback calls this again.
     *
     * The backing store has to cover exactly the device pixels of the box.
     * Otherwise the browser scales it to fit, and the whole view goes soft.
     * Only the device pixel content box measures that size exactly.
     * clientWidth is in CSS pixels and already rounded,
     * and a grid track of `1fr` lands on a fraction of a pixel most of the time.
     * Rounding the CSS size is the fallback for when no resize callback has measured the box.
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

    /** When the earliest span starts, in epoch milliseconds like the span times. */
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
        // A page created hidden gets no frames, so it gets no resize callback either.
        // Receiving spans is the other point at which the canvas is known to be laid out.
        this.resizeCanvas();

        const previousStartMs = this.startMs;
        const previousDurationMs = this.durationMs;
        const previousAnchorSpan = this.findAnchorSpan();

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
        this.keepTimeRange(previousStartMs, previousDurationMs, previousAnchorSpan);
        this.arrangeSpans();
        this.updateSpanLocations();
        this.updateSpanColors();

        this.setHotSpan();

        // setHotSpan reports nothing during a scroll bar or minimap drag.
        this.reportActiveSpan();

        this.render();
    }

    /**
     * Sets the callback for changes to the active span.
     * The active span is the span that the detail panel shows.
     * It changes on hover as well as on click.
     * It also changes when spans arrive, because each span is then a new SpanItem.
     */
    public setActiveSpanChangedCallback(callback: (span?: SpanItem) => void) {
        this.activeSpanChangedCallback = callback;
    }

    /**
     * Sets the callback for when the user selects a span or clears the selection.
     * Hovering doesn't change the selection,
     * so the selected span is the one worth putting in the URL.
     */
    public setSelectedSpanChangedCallback(callback: (span?: SpanItem) => void) {
        this.selectedSpanChangedCallback = callback;
    }

    /**
     * Whether a scroll bar drag, minimap drag or zoom selection is in progress.
     * New spans for the same trace should wait until this is false.
     * Otherwise the drag would move or zoom the view to the wrong place.
     */
    public get isDragging(): boolean {
        return this.scrollBars.isDragging
            || this.minimap.isDragging
            || this.zoomSelection !== undefined;
    }

    /** Sets the callback for when isDragging becomes false. */
    public setDragEndedCallback(callback: () => void) {
        this.dragEndedCallback = callback;
    }

    /** Sets the callback for changes to the colour groups, or to their colours. */
    public setSpanColorGroupsChangedCallback(callback: (groups: readonly SpanColorGroup[]) => void) {
        this.spanColorGroupsChangedCallback = callback;
    }

    private readonly canvasElement_pointermove = (e: PointerEvent) => {
        if (
            (this.scrollBars.isDragging && !this.scrollBars.isDraggedBy(e.pointerId))
            || (this.minimap.isDragging && !this.minimap.isDraggedBy(e.pointerId))
        ) {
            return;
        }

        this.scrollBars.show();
        this.pointerX = e.offsetX * devicePixelRatioCache;
        this.pointerY = e.offsetY * devicePixelRatioCache;

        if (this.zoomSelection !== undefined) {
            // The pointerup or the Shift keyup can go to another window entirely.
            // A pointer move is then the first chance to notice the release.
            if (!e.shiftKey || (e.buttons & 1) === 0) {
                this.cancelZoomSelection();
                return;
            }

            this.zoomSelection.endX = this.clampToCanvasX(this.pointerX);
            this.zoomSelection.pointerY = this.pointerY;

            this.render();
            return;
        }

        if (this.minimap.isDragging) {
            this.minimap.continueDrag(e, this.pointerX, this.pointerY);
            return;
        }

        if (this.scrollBars.isDragging) {
            const { left, top } =
                this.scrollBars.getDraggedPosition(this.pointerX, this.pointerY);

            this.left = left;
            this.top = top;

            this.render();
            return;
        }

        if (this.isPanning) {
            // Pans by how far the pointer has moved rather than by movementX,
            // so the view keeps pace with the cursor.
            // Pointer positions are in device pixels, like left and top. movementX is not.
            this.panBy(this.pointerX - this.panPointerX, this.pointerY - this.panPointerY);

            this.panPointerX = this.pointerX;
            this.panPointerY = this.pointerY;
        }

        this.setHotSpan();

        this.render();
    };

    private readonly canvasElement_pointerdown = (e: PointerEvent) => {
        if (
            this.zoomSelection !== undefined
            || this.scrollBars.isDragging
            || this.minimap.isDragging
        ) {
            return;
        }

        const pointerX = e.offsetX * devicePixelRatioCache;
        const pointerY = e.offsetY * devicePixelRatioCache;

        // The position is checked instead of isHot,
        // because a touch has no pointermove before its pointerdown.
        if (!this.isPanning && this.minimap.contains(pointerX, pointerY)) {
            if (e.button === 0) {
                this.clearHotSpan();
                this.minimap.beginDrag(e, pointerX, pointerY);
            }

            return;
        }

        if (e.shiftKey && e.button === 0) {
            // The selection band is drawn against the current view, so the view has to stop moving.
            this.stopViewAnimation();
            this.beginZoomSelection(e);
            return;
        }

        if (this.scrollBars.isHot && e.button === 0) {
            // The drag sets the view's position, and a running animation would overwrite it.
            this.stopViewAnimation();
            this.scrollBars.beginDrag(e.pointerId, pointerX, pointerY);
            return;
        }

        this.canvasElement.setPointerCapture(e.pointerId);
        this.canvasElement.classList.add("panning");

        this.panPointerX = pointerX;
        this.panPointerY = pointerY;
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
                this.zoomToPixelRange(
                    selection.startX,
                    this.clampToCanvasX(e.offsetX * devicePixelRatioCache)
                );
            }

            this.finishDrag();
            return;
        }

        if (this.minimap.isDragging) {
            if (this.minimap.isDraggedBy(e.pointerId)) {
                if (e.type === "pointerup") {
                    this.minimap.finishDrag();
                } else {
                    this.minimap.cancelDrag();
                }
            }

            return;
        }

        if (this.scrollBars.isDragging) {
            if (this.scrollBars.isDraggedBy(e.pointerId)) {
                this.endScrollBarDrag();
            }

            return;
        }

        if (this.isPanning) {
            this.canvasElement.releasePointerCapture(e.pointerId);
            this.canvasElement.classList.remove("panning");
            this.isPanning = false;
        }
    };

    /**
     * Ends a zoom selection, scroll bar drag or minimap drag that has lost its pointer capture.
     * A pointerup ends the selection or drag before the capture is released,
     * so a selection or drag still in progress here lost its capture some other way.
     */
    private readonly canvasElement_lostpointercapture = (e: PointerEvent) => {
        if (e.pointerId === this.zoomSelection?.pointerId) {
            this.cancelZoomSelection();
        }

        if (this.scrollBars.isDraggedBy(e.pointerId)) {
            this.endScrollBarDrag();
        }

        if (this.minimap.isDraggedBy(e.pointerId)) {
            this.minimap.cancelDrag();
        }
    };

    /** Reads the colours again after a change of color-scheme. See COLOR_SCHEME_PROBE_PROPERTY. */
    private readonly canvasElement_transitionend = (e: TransitionEvent) => {
        if (e.target === this.canvasElement && e.propertyName === COLOR_SCHEME_PROBE_PROPERTY) {
            this.reloadStyle();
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

        this.finishDrag();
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

        // No span is hot during a selection.
        // Otherwise the detail panel would change for every span that the drag crosses.
        this.scrollBars.clearHot();
        this.clearHotSpan();

        // Keys are listened for on the window, because the canvas never takes focus.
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

        // Releasing capture throws if the pointer no longer exists.
        // After a pointercancel, the pointer can be gone.
        if (this.canvasElement.hasPointerCapture(selection.pointerId)) {
            this.canvasElement.releasePointerCapture(selection.pointerId);
        }

        return selection;
    }

    private endScrollBarDrag() {
        this.scrollBars.endDrag();

        this.finishDrag();
    }

    /**
     * Updates what is hot, redraws, and then calls the drag ended callback.
     * Call this whenever isDragging becomes false.
     */
    private finishDrag() {
        this.setHotSpan();
        this.render();

        this.dragEndedCallback?.();
    }

    /**
     * Zooms so that a range of canvas x fills the canvas width.
     * When the zoom limit stops short of that, the view still centres on the range.
     */
    private zoomToPixelRange(fromX: number, toX: number) {
        const selectionWidth = Math.abs(toX - fromX);

        if (selectionWidth < MIN_ZOOM_SELECTION_CSS_PIXELS * devicePixelRatioCache) {
            return;
        }

        const canvasWidth = this.canvasElement.width;
        const centreContentPosition =
            (((fromX + toX) / 2) - this.left) / (canvasWidth * this.zoomRatio);
        const zoomRatio = this.clampZoomRatio(this.zoomRatio * (canvasWidth / selectionWidth));

        this.animateViewTo({
            zoomRatio,
            left: (canvasWidth / 2) - (centreContentPosition * (canvasWidth * zoomRatio)),
            top: this.top,
        });
    }

    /**
     * The height of all the rows together, in device pixels.
     * Zooming doesn't change this height.
     */
    private get contentHeight(): number {
        return this.spansByRow.length * this.spanRowOffset;
    }

    /**
     * Returns the part of the trace that a view shows.
     * Rows hidden behind the time line don't count as shown.
     */
    private getVisibleArea(view: ViewState): MinimapArea {
        const contentWidth = this.canvasElement.width * view.zoomRatio;

        return {
            left: -view.left / contentWidth,
            top: (this.timeLineHeight - view.top) / this.contentHeight,
            width: 1 / view.zoomRatio,
            height: (this.canvasElement.height - this.timeLineHeight) / this.contentHeight,
        };
    }

    /**
     * Returns the view that centres on a position in the trace.
     * The position is given as fractions of the trace's whole width and height.
     * Near an edge of the trace, the view stops at the edge instead of centring on the position.
     * When the trace is narrower or shorter than the view,
     * the view starts at the trace's left or top edge.
     */
    private getViewCentredOn(x: number, y: number, zoomRatio: number): ViewState {
        const getOffset = (position: number, viewLength: number, contentLength: number) =>
            Math.round(Math.min(
                0,
                Math.max(viewLength - contentLength, (viewLength / 2) - (position * contentLength))
            ));

        const canvasWidth = this.canvasElement.width;
        const viewportHeight = this.canvasElement.height - this.timeLineHeight;

        return {
            zoomRatio,
            left: getOffset(x, canvasWidth, canvasWidth * zoomRatio),
            top: this.timeLineHeight + getOffset(y, viewportHeight, this.contentHeight),
        };
    }

    /** Returns the view that a selection on the minimap zooms to. */
    private getMinimapSelectionView(selection: MinimapSelection): ViewState {
        return this.getViewCentredOn(
            (selection.startX + selection.endX) / 2,
            selection.pointerY,
            this.clampZoomRatio(1 / Math.abs(selection.endX - selection.startX))
        );
    }

    /** Fits the trace to the canvas width, and scrolls to the first row. */
    private resetView() {
        this.animateViewTo(this.fittedView);
    }

    /** Fits the trace to the canvas width, and scrolls to the first row, without an animation. */
    public fitTrace() {
        this.stopViewAnimation();
        this.applyView(this.fittedView);
    }

    private get fittedView(): ViewState {
        return { zoomRatio: 1, left: 0, top: this.timeLineHeight };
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

    /**
     * Stops the view animation, leaving the view wherever the animation had got to.
     * Whatever interrupted the animation carries on from there.
     */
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

        // A frame's timestamp is when the frame began.
        // That can be a little before the animation started, so progress is clamped at zero.
        const progress =
            Math.min(1, Math.max(0, (timeMs - animation.startTimeMs) / animation.durationMs));

        if (progress < 1) {
            animation.frameId = requestAnimationFrame(this.viewAnimation_frame);
            this.applyView(
                interpolateView(
                    animation.from,
                    animation.to,
                    this.canvasElement.width,
                    easeOutCubic(progress)
                )
            );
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

        // The spans have moved under the pointer, so a different span may be under it now.
        this.setHotSpan();

        this.render();
    }

    /**
     * The furthest that the view may zoom in.
     * A zoom ratio of 1 fits the whole trace, and the limit is never below 1,
     * so even a trace shorter than MIN_VISIBLE_WINDOW_MS can be shown whole.
     */
    private get maxZoomRatio(): number {
        return Math.max(1, this.durationMs / MIN_VISIBLE_WINDOW_MS);
    }

    private clampZoomRatio(zoomRatio: number): number {
        return Math.min(zoomRatio, this.maxZoomRatio);
    }

    private clampToCanvasX(x: number): number {
        return Math.min(Math.max(x, 0), this.canvasElement.width);
    }

    private readonly canvasElement_dblclick = (e: MouseEvent) => {
        if (this.scrollBars.isHot) {
            return;
        }

        this.resetView();

        const isOnMinimap = this.minimap.contains(
            e.offsetX * devicePixelRatioCache,
            e.offsetY * devicePixelRatioCache
        );

        if (!isOnMinimap) {
            this.setSelectedSpan(undefined);
        }

        this.setHotSpan();

        this.render();
    };

    private readonly canvasElement_pointerout = () => {
        this.pointerX = -1;
        this.pointerY = -1;

        this.scrollBars.hide();
        this.minimap.clearHot();
        this.clearHotSpan();

        this.render();
    };

    private readonly canvasElement_wheel = (e: WheelEvent) => {
        e.preventDefault();

        if (this.scrollBars.isDragging || this.minimap.isDragging) {
            return;
        }

        // Trackpads and high-resolution mouse wheels report pixel deltas.
        // Those pan and zoom more gently than the line deltas from an ordinary wheel.
        const isTrackpad = e.deltaMode === WheelEvent.DOM_DELTA_PIXEL;
        const scrollFactor = isTrackpad ? 0.2 : 1;

        const isHorizontalScroll = Math.abs(e.deltaX) > Math.abs(e.deltaY);

        if (e.altKey) {
            // Alt pans in both directions.
            // Shift and Alt together swap the directions, so a vertical wheel pans sideways.
            const deltaX = e.shiftKey ? e.deltaY : e.deltaX;
            const deltaY = e.shiftKey ? e.deltaX : e.deltaY;

            this.panBy(-Math.round(deltaX * scrollFactor), -Math.round(deltaY * scrollFactor));
        } else if (isHorizontalScroll) {
            // Horizontal scrolling pans.
            this.panBy(-Math.round(e.deltaX * scrollFactor), 0);
        } else {
            // Vertical scrolling zooms about the part of the trace under the pointer.
            // With the pointer on the minimap, that part can be outside the main view.
            // The zoom is then about the nearest side edge of the canvas.
            const zoomX = this.minimap.isHot
                ? this.clampToCanvasX(
                    this.left + (
                        this.minimap.getPosition(this.pointerX, this.pointerY).x
                        * this.canvasElement.width
                        * this.zoomRatio
                    )
                )
                : this.pointerX;

            const zoomIntensity = isTrackpad ? 0.05 : 0.3;
            const scale = e.deltaY > 0 ? (1 - zoomIntensity) : (1 + zoomIntensity);

            // A tick during an animation zooms on from where the animation is heading.
            // Otherwise a fast spin would only ever zoom one tick past where the view had reached.
            const zoomRatio =
                this.clampZoomRatio((this.viewAnimation?.to.zoomRatio ?? this.zoomRatio) * scale);

            // The zoom is anchored on what is at zoomX in the current view,
            // not in the view that a running animation is heading to,
            // because the current view is the one on screen.
            const scrolledContentPosition =
                (zoomX - this.left) / (this.canvasElement.width * this.zoomRatio);

            const target = {
                zoomRatio,
                left: zoomX
                    - (scrolledContentPosition * (this.canvasElement.width * zoomRatio)),
                top: this.viewAnimation?.to.top ?? this.top,
            };

            this.animateViewTo(target, WHEEL_ANIMATION_DURATION_MS);

            return;
        }

        // The spans and scroll bars have moved, so what is under the pointer may have changed.
        this.setHotSpan();

        this.render();
    };

    /**
     * Moves the view by a distance in device pixels.
     * A running animation's start and end views move by the same distance,
     * so a zoom in progress carries on instead of snapping back.
     */
    private panBy(deltaX: number, deltaY: number) {
        this.left += deltaX;
        this.top += deltaY;

        const animation = this.viewAnimation;

        if (animation === undefined) {
            return;
        }

        const shift = (view: ViewState): ViewState => ({
            ...view,
            left: view.left + deltaX,
            top: view.top + deltaY,
        });

        animation.from = shift(animation.from);
        animation.to = shift(animation.to);
    }

    /**
     * Returns the span that keepTimeRange keeps at the same horizontal position.
     * The anchor is the selected span if it is on screen, and otherwise the span nearest the middle of the view.
     * Returns undefined when no span is on screen.
     */
    private findAnchorSpan(): SpanItem | undefined {
        const { width, height } = this.canvasElement;
        let anchorSpan: SpanItem | undefined;
        let anchorDistance = Infinity;

        for (const span of this.filteredSpans) {
            const left = this.left + span.absolutePixelPositionX;
            const right = left + span.pixelWidth;
            const top = this.top + span.absolutePixelPositionY;
            const bottom = top + this.spanHeightTotal;

            if (right < 0 || left > width || bottom < this.timeLineHeight || top > height) {
                continue;
            }

            if (span.id === this.selectedSpanId) {
                return span;
            }

            const distance = Math.hypot(
                ((left + right) - width) / 2,
                ((top + bottom) - (this.timeLineHeight + height)) / 2
            );

            if (distance < anchorDistance) {
                anchorSpan = span;
                anchorDistance = distance;
            }
        }

        return anchorSpan;
    }

    /**
     * Keeps a zoomed or panned view on the same time range after the spans have changed.
     * New spans can change the clock offsets, which moves all of a clock's spans in time.
     * The view therefore follows the anchor span, so that span stays at the same horizontal position.
     * The anchor span is one that was on screen before the change. See findAnchorSpan.
     * A view that shows the whole trace is left alone, so it still shows the whole trace.
     * The caller must then call updateSpanLocations.
     */
    private keepTimeRange(
        previousStartMs: number,
        previousDurationMs: number,
        previousAnchorSpan: SpanItem | undefined
    ) {
        const animation = this.viewAnimation;
        const view = { zoomRatio: this.zoomRatio, left: this.left, top: this.top };

        if (
            previousDurationMs <= 0
            || this.durationMs <= 0
            || this.isWholeTraceShown(animation?.to ?? view)
        ) {
            return;
        }

        const anchorSpan = previousAnchorSpan && this.spansById.get(previousAnchorSpan.id);
        const anchorMoveMs = previousAnchorSpan === undefined || anchorSpan === undefined
            ? 0
            : anchorSpan.adjustedStartTimeMs - previousAnchorSpan.adjustedStartTimeMs;

        const zoomScale = this.durationMs / previousDurationMs;
        const startOffset =
            (this.startMs - previousStartMs - anchorMoveMs) / previousDurationMs * this.canvasElement.width;

        const convert = (from: ViewState): ViewState => ({
            zoomRatio: from.zoomRatio * zoomScale,
            left: from.left + (startOffset * from.zoomRatio),
            top: from.top,
        });

        const { zoomRatio, left } = convert(view);

        this.zoomRatio = zoomRatio;
        this.left = left;

        if (animation !== undefined) {
            animation.from = convert(animation.from);
            animation.to = convert(animation.to);
        }
    }

    /** Whether a view shows the trace from start to end. */
    private isWholeTraceShown(view: ViewState): boolean {
        const canvasWidth = this.canvasElement.width;

        return view.left >= 0 && view.left + (canvasWidth * view.zoomRatio) <= canvasWidth;
    }

    private readonly canvasElement_resized = (entries: ResizeObserverEntry[]) => {
        const devicePixelBox = entries[entries.length - 1]?.devicePixelContentBoxSize?.[0];

        // A size of zero means that the canvas isn't being painted, not that it has no size.
        // Using zero would shrink the canvas to a single pixel,
        // so the CSS size is used until the canvas is painted again.
        this.observedDevicePixelWidth = devicePixelBox?.inlineSize || undefined;
        this.observedDevicePixelHeight = devicePixelBox?.blockSize || undefined;

        if (this.resizeCanvas()) {
            this.updateSpanLocations();
            this.setHotSpan();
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
     * Watches for the device pixel ratio to change, because the browser has no event for that.
     * A media query for the current ratio stops matching when the ratio changes.
     * The query reports only once, so each change sets up a new one.
     */
    private watchDevicePixelRatio() {
        this.devicePixelRatioQuery = matchMedia(`(resolution: ${devicePixelRatioCache}dppx)`);
        this.devicePixelRatioQuery.addEventListener(
            "change",
            this.devicePixelRatio_changed,
            { once: true }
        );
    }

    /**
     * Applies options that the host owns and pushes in.
     * The renderer keeps no options of its own,
     * so the same renderer can sit behind a query string, a settings panel or nothing at all.
     */
    public setOptions(options: TraceViewOptions) {
        const isTimingChanged = options.adjustClockSkew !== this.adjustClockSkew;
        const isArrangeNeeded =
            isTimingChanged
            || options.spanGrouping !== this.spanGrouping
            || !isSameSet(options.hiddenSpanNames, this.hiddenSpanNames)
            || !isSameSet(options.hiddenSpanIds, this.hiddenSpanIds);
        const isRenderNeeded =
            options.highlightSelfTime !== this.highlightSelfTime
            || options.showMinimap !== this.minimap.isEnabled;

        this.spanGrouping = options.spanGrouping;
        this.adjustClockSkew = options.adjustClockSkew;
        this.highlightSelfTime = options.highlightSelfTime;
        this.minimap.isEnabled = options.showMinimap;
        this.hiddenSpanNames = options.hiddenSpanNames;
        this.hiddenSpanIds = options.hiddenSpanIds;

        this.applySelectedSpanId(options.selectedSpanId);

        if (!isArrangeNeeded) {
            if (isRenderNeeded) {
                this.setHotSpan();
                this.render();
            }

            return;
        }

        if (isTimingChanged) {
            this.updateSpanTimes();
        }

        this.arrangeSpans();
        this.updateSpanLocations();
        this.setHotSpan();
        this.render();
    }

    /** The selected span. Undefined when no span is selected, or when the trace doesn't have the span. */
    private get selectedSpan(): SpanItem | undefined {
        return this.selectedSpanId === undefined
            ? undefined
            : this.spansById.get(this.selectedSpanId);
    }

    /** The span that the detail panel shows: the hot span, or the selected span when no span is hot. */
    private get activeSpan(): SpanItem | undefined {
        return this.hotSpan ?? this.selectedSpan;
    }

    /**
     * Selects the span with the given id, or clears the selection when there is no id.
     * The id comes from the host, so this doesn't call the selected span callback.
     * The id can arrive before its span does. The span is then selected when it arrives.
     */
    private applySelectedSpanId(spanId?: string) {
        if (spanId === this.selectedSpanId) {
            return;
        }

        this.selectedSpanId = spanId;

        this.reportActiveSpan();
        this.render();
    }

    private setSelectedSpan(span?: SpanItem) {
        this.selectedSpanId = span?.id;

        this.selectedSpanChangedCallback?.(span);

        this.reportActiveSpan();
        this.render();
    }

    /** Reports the active span to the callback when it has changed. */
    private reportActiveSpan() {
        const activeSpan = this.activeSpan;

        if (this.lastReportedActiveSpan === activeSpan) {
            return;
        }

        this.lastReportedActiveSpan = activeSpan;
        this.activeSpanChangedCallback?.(activeSpan);
    }

    private clearHotSpan() {
        this.hotSpan = undefined;
        this.reportActiveSpan();
    }

    /**
     * Sets what is hot from what is under the pointer: a scroll bar, the minimap or a span.
     * Call this after anything that can move them, because the pointer may not move afterwards.
     * The scroll bars and the minimap are drawn over the spans,
     * so no span is hot while a scroll bar or the minimap is hot.
     * No span is hot while the pointer is off the canvas either.
     */
    private setHotSpan() {
        if (this.scrollBars.isDragging || this.minimap.isDragging) {
            return;
        }

        if (this.isPanning || this.zoomSelection !== undefined) {
            this.scrollBars.clearHot();
            this.minimap.clearHot();
        } else {
            this.scrollBars.updateHot(this.pointerX, this.pointerY);
            this.minimap.updateHot(this.pointerX, this.pointerY);
        }

        // The row under the pointer. This inverts how arrangeSpans sets absolutePixelPositionY.
        const hotRowIndex = Math.floor((this.pointerY - this.top) / this.spanRowOffset);

        // pointerX is -1 after the pointer leaves the canvas.
        // An animation can still be moving the view then, and each of its frames calls this.
        this.hotSpan = this.scrollBars.isHot || this.minimap.isHot || this.pointerX < 0
            ? undefined
            : (this.spansByRow[hotRowIndex] ?? [])
                .find(s =>
                    (this.left + s.absolutePixelPositionX) < this.pointerX
                    && (this.left + s.absolutePixelPositionX + s.pixelWidth) > this.pointerX
                );

        this.reportActiveSpan();
    }

    private arrangeSpans() {
        this.spansByRow = [];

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

        if (this.spanGrouping !== SpanGrouping.None) {
            this.arrangeSpansGrouped(spansToRemove);
        } else {
            const placedSpans = new Set<SpanItem>();

            // Places each span at the end of the first row below its parent that has room for it.
            // A child can start before its parent, so start order doesn't put parents first.
            // Each span places its parent first, so every span is on a lower row than its parent.
            // Hiding a span hides its descendants too,
            // so the ancestors of every span that is shown are shown as well.
            const placeSpan = (span: SpanItem) => {
                if (placedSpans.has(span)) {
                    return;
                }

                placedSpans.add(span);

                if (span.parent !== undefined) {
                    placeSpan(span.parent);
                }

                let isInserted = false;
                for (
                    let rowIndex = (span.parent?.rowIndex ?? -1) + 1;
                    rowIndex < this.spansByRow.length;
                    rowIndex++
                ) {
                    const rowSpans = this.spansByRow[rowIndex];
                    if (
                        rowSpans[rowSpans.length - 1].adjustedEndTimeMs > span.adjustedStartTimeMs
                    ) {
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
            };

            for (const span of this.filteredSpans) {
                placeSpan(span);
            }
        }

        for (const span of this.filteredSpans) {
            span.absolutePixelPositionY = this.spanRowOffset * span.rowIndex;
        }

        this.minimap.invalidateSpans();
    }

    /**
     * Places each span below its parent, so that each subtree reads as one block.
     * When a span starts while an earlier sibling is still running,
     * the span and its subtree are laid out on their own as a block.
     * The block then goes in whole, above or below the sibling's block but never inside it.
     * A span overruns its parent when it ends after the parent.
     * An overrunning span would take rows that the parent's later siblings need.
     * So overrunning spans and their subtrees are placed later than the other spans, as blocks of their own.
     * With SpanGrouping.Contained, they are placed after every other span in the trace.
     * With SpanGrouping.All, they are placed after the other spans in the innermost block that holds their parent.
     * That block then moves as a whole, so its overrunning spans stay near their parents.
     * With SpanGrouping.All, the first of several overlapping siblings is laid out as a block too.
     * A sibling then counts as running until the last span in its block ends.
     * A span whose parent isn't in the trace goes in as a block too, as high up as it fits.
     */
    private arrangeSpansGrouped(spansToRemove?: Set<SpanItem>) {
        const keepOverrunningSpansInBlocks = this.spanGrouping === SpanGrouping.All;
        const placedSpans = new Set<SpanItem>();
        let overrunningSpans: SpanItem[] = [];
        const siblingSweeps = new Map<SpanItem | string | undefined, SiblingSweep>();

        // When the last span of each block ends, keyed by the block's top span.
        // Only filled in when blocks keep their overrunning spans.
        const blockEndTimesMs = new Map<SpanItem, number>();

        // How many blocks the span being placed is nested in.
        let blockDepth = 0;

        // Spans whose parent isn't in the trace, grouped by the parent id that they name.
        // Spans that name the same parent are siblings, even when that parent is missing.
        const parentlessSpansByParentId = new Map<string | undefined, SpanItem[]>();

        for (const span of this.filteredSpans) {
            if (span.parent !== undefined) {
                continue;
            }

            let siblings = parentlessSpansByParentId.get(span.parentSpanId);

            if (siblings === undefined) {
                siblings = [];
                parentlessSpansByParentId.set(span.parentSpanId, siblings);
            }

            siblings.push(span);
        }

        // Finds which of a span's earlier siblings are placed and still running when it starts.
        // A sibling in blockEndTimesMs counts as running until the last span in its block ends.
        // Each sweep only moves forward through a list of siblings,
        // so the siblings in a list have to be asked about in start order.
        // Every caller below keeps to that order.
        const getRunningSiblings = (span: SpanItem): readonly SpanItem[] => {
            const siblingsKey = span.parent ?? span.parentSpanId;
            const siblings = span.parent?.children
                ?? parentlessSpansByParentId.get(span.parentSpanId)!;

            let sweep = siblingSweeps.get(siblingsKey);

            if (sweep === undefined) {
                sweep = { nextIndex: 0, running: [] };
                siblingSweeps.set(siblingsKey, sweep);
            }

            while (sweep.nextIndex < siblings.length && siblings[sweep.nextIndex] !== span) {
                const sibling = siblings[sweep.nextIndex++]!;

                if (placedSpans.has(sibling)) {
                    sweep.running.push(sibling);
                }
            }

            sweep.running = sweep.running.filter(
                s => (blockEndTimesMs.get(s) ?? s.adjustedEndTimeMs) > span.adjustedStartTimeMs
            );

            return sweep.running;
        };

        // Whether the next sibling that is shown starts before the span ends.
        const overlapsNextSibling = (
            span: SpanItem,
            siblings: readonly SpanItem[],
            index: number
        ): boolean => {
            let nextIndex = index + 1;

            while (nextIndex < siblings.length && spansToRemove?.has(siblings[nextIndex]!) === true) {
                nextIndex++;
            }

            return nextIndex < siblings.length
                && siblings[nextIndex]!.adjustedStartTimeMs < span.adjustedEndTimeMs;
        };

        // Places a span and its subtree, adding each span to the end of the first row with room.
        // That is enough for a span that overlaps none of the siblings placed before it.
        const placeInline = (span: SpanItem, rows: SpanItem[][], firstRowIndex: number) => {
            let rowIndex = firstRowIndex;

            while (
                rowIndex < rows.length
                && (rows[rowIndex]!.at(-1)?.adjustedEndTimeMs ?? 0) > span.adjustedStartTimeMs
            ) {
                rowIndex++;
            }

            span.rowIndex = rowIndex;
            (rows[rowIndex] ??= []).push(span);
            placedSpans.add(span);
            span.childrenDepth = 0;
            let overrunningChildrenEndMs = -Infinity;

            for (const [index, child] of span.children.entries()) {
                if (spansToRemove?.has(child) === true) {
                    continue;
                }

                if (isOverrunningParent(child, span)) {
                    overrunningSpans.push(child);
                    overrunningChildrenEndMs = Math.max(
                        overrunningChildrenEndMs,
                        child.adjustedEndTimeMs
                    );
                    continue;
                }

                const runningSiblings = getRunningSiblings(child);

                // A child with no running siblings still needs a block if it overlaps a sibling placed later.
                // Otherwise its overrunning spans would be placed after that sibling, away from the child.
                const needsBlock = runningSiblings.length > 0
                    || (
                        keepOverrunningSpansInBlocks
                        && blockDepth < MAX_BLOCK_DEPTH
                        && (
                            overrunningChildrenEndMs > child.adjustedStartTimeMs
                            || overlapsNextSibling(child, span.children, index)
                        )
                    );

                if (needsBlock) {
                    placeFitted(child, rows, runningSiblings);
                } else {
                    placeInline(child, rows, rowIndex + 1);
                }

                span.childrenDepth = Math.max(
                    span.childrenDepth,
                    child.rowIndex + child.childrenDepth - rowIndex
                );
            }
        };

        const placeFitted = (
            span: SpanItem,
            rows: SpanItem[][],
            runningSiblings: readonly SpanItem[]
        ) => {
            const blockRows: SpanItem[][] = [];

            // Overrunning spans in a block past the depth limit go to the block around it instead.
            if (keepOverrunningSpansInBlocks && blockDepth < MAX_BLOCK_DEPTH) {
                const outerOverrunningSpans = overrunningSpans;
                overrunningSpans = [];
                blockDepth++;

                placeInline(span, blockRows, 0);
                placeOverrunningSpans(blockRows);

                blockDepth--;
                overrunningSpans = outerOverrunningSpans;

                // placeInline leaves overrunning spans out of childrenDepth.
                // Later siblings have to clear those spans too, so childrenDepth has to cover the whole block.
                span.childrenDepth = blockRows.length - 1;
                blockEndTimesMs.set(
                    span,
                    blockRows.reduce(
                        (endMs, rowSpans) => Math.max(endMs, rowSpans.at(-1)?.adjustedEndTimeMs ?? 0),
                        0
                    )
                );
            } else {
                placeInline(span, blockRows, 0);
            }

            const siblingsByRow = runningSiblings.toSorted((a, b) => a.rowIndex - b.rowIndex);
            let siblingIndex = 0;
            let rowIndex = (span.parent?.rowIndex ?? -1) + 1;

            for (; ;) {
                rowIndex = findBlockRowIndex(rows, blockRows, rowIndex);

                // rowIndex only increases, so a sibling that is above the block stays above it.
                while (
                    siblingIndex < siblingsByRow.length
                    && getSubtreeEndRowIndex(siblingsByRow[siblingIndex]!) <= rowIndex
                ) {
                    siblingIndex++;
                }

                const sibling = siblingsByRow[siblingIndex];

                if (sibling === undefined || sibling.rowIndex >= rowIndex + blockRows.length) {
                    break;
                }

                rowIndex = getSubtreeEndRowIndex(sibling);
            }

            while (rows.length < rowIndex + blockRows.length) {
                rows.push([]);
            }

            for (const [offset, blockRowSpans] of blockRows.entries()) {
                const rowSpans = rows[rowIndex + offset]!;

                for (const blockSpan of blockRowSpans) {
                    blockSpan.rowIndex = rowIndex + offset;
                    rowSpans.splice(findRowGap(rowSpans, blockSpan), 0, blockSpan);
                }
            }
        };

        // Places the overrunning spans collected so far, in rounds and in start order.
        // A block that doesn't keep its overrunning spans adds them here, and they go in the next round.
        const placeOverrunningSpans = (rows: SpanItem[][]) => {
            while (overrunningSpans.length > 0) {
                const round = overrunningSpans.sort(compareSpanStarts);
                overrunningSpans = [];

                // An earlier pass may have swept past these spans, and a sweep can't go back.
                // Deleting a sweep makes it start again from the earliest sibling.
                for (const span of round) {
                    siblingSweeps.delete(span.parent);
                }

                for (const span of round) {
                    placeFitted(span, rows, getRunningSiblings(span));
                }
            }
        };

        // Spans with no parent in the trace are fitted into the first rows with room.
        // Adding one to the end of a row would put it below every row that holds a later span.
        // For a span whose parent is missing, those rows are most of the trace.
        for (const span of this.filteredSpans) {
            if (span.parent === undefined) {
                placeFitted(span, this.spansByRow, getRunningSiblings(span));
            }
        }

        placeOverrunningSpans(this.spansByRow);
    }

    private updateSpanColors() {
        const groupsByValue = new Map<unknown, SpanColorGroup>();
        let otherGroup: SpanColorGroup | undefined;

        for (const span of this.spans) {
            const value = span.attributes[this.spanColorSelector];
            // A Map compares arrays and objects by identity, so they are grouped by their text instead.
            const key = typeof value === "object" && value !== null ? formatAttributeValue(value) : value;
            let group = groupsByValue.get(key);

            if (group === undefined) {
                const color = this.spanBackgroundColors[groupsByValue.size];

                if (color !== undefined) {
                    group = { value, color, spanCount: 0 };
                } else {
                    otherGroup ??= {
                        value: undefined,
                        color: this.spanOtherColor,
                        spanCount: 0,
                        otherValueCount: 0,
                    };
                    otherGroup.otherValueCount!++;
                    group = otherGroup;
                }

                groupsByValue.set(key, group);
            }

            group.spanCount++;
            span.color = group.color;
        }

        this.spanColorGroupsChangedCallback?.([...new Set(groupsByValue.values())]);
        this.minimap.invalidateSpans();
    }

    private render() {
        this.canvasContext.clearRect(0, 0, this.canvasElement.width, this.canvasElement.height);

        // Resizing the canvas resets the context's state,
        // so the text settings are set again on every render.
        this.canvasContext.font = this.font;
        this.canvasContext.textBaseline = "middle";

        const msToPixels = (this.canvasElement.width / this.durationMs) * this.zoomRatio;
        const tickTimes = this.getTickTimes(msToPixels);

        this.canvasContext.fillStyle = this.timeGridColor;
        for (const timeMs of tickTimes) {
            this.canvasContext.fillRect(
                Math.round(this.left + (timeMs * msToPixels)),
                this.timeLineHeight,
                1,
                this.canvasElement.height
            );
        }

        const minChildTimeShadingPixelWidth =
            MIN_CHILD_TIME_SHADING_CSS_PIXELS * devicePixelRatioCache;

        const selectedSpan = this.selectedSpan;
        const activeSpanAncestors = getAncestors(this.activeSpan);

        for (const span of this.filteredSpans) {
            // Skip spans that are entirely off the canvas.
            if (
                span.absolutePixelPositionX + span.pixelWidth + this.left < 0
                || span.absolutePixelPositionX + this.left > this.canvasElement.width
                || span.absolutePixelPositionY + this.spanHeightTotal + this.top < 0
                || span.absolutePixelPositionY + this.top > this.canvasElement.height) {
                continue;
            }

            const isHot = span === this.hotSpan;
            const isSelected = span === selectedSpan;
            const isActiveSpanAncestor = activeSpanAncestors.has(span);

            this.canvasContext.fillStyle = span.color;
            this.renderSpanBackground(span);

            if (
                this.highlightSelfTime
                && span.children.length > 0
                && span.pixelWidth >= minChildTimeShadingPixelWidth
            ) {
                this.canvasContext.fillStyle = this.spanChildTimeOverlayColor;
                this.renderSpanChildTime(span);
            }

            if (span.statusCode === StatusCode.Error) {
                this.canvasContext.fillStyle = this.spanErrorOverlayColor;
                this.renderSpanBackground(span);
            }

            if (isActiveSpanAncestor) {
                this.canvasContext.fillStyle = this.spanParentOverlayColor;
                this.renderSpanBackground(span);
            }

            switch (span.kind) {
                case SpanKind.Client:
                case SpanKind.Producer:
                    {
                        const left = this.getSpanLeft(span);
                        const bottom =
                            this.getSpanTop(span) + this.spanHeightInner + this.spanBorderWidth;

                        this.canvasContext.beginPath();
                        this.canvasContext.moveTo(left, bottom)
                        this.canvasContext.lineTo(
                            left + span.pixelWidth - this.spanBorderWidth,
                            bottom
                        );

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
                        this.canvasContext.lineTo(
                            left + span.pixelWidth - this.spanBorderWidth,
                            top
                        );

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
                const absoluteTextLeft = this.left + Math.round(
                    span.absolutePixelPositionX + this.spanInnerPadding + this.spanBorderWidth
                );
                const absoluteTextWidth =
                    span.pixelWidth - (this.spanBorderWidth * 2) - (this.spanInnerPadding * 2);
                const effectiveTextLeft = Math.max(0, absoluteTextLeft);
                const effectiveTextWidth = Math.min(
                    this.canvasElement.width,
                    this.canvasElement.width - absoluteTextLeft,
                    absoluteTextWidth - (effectiveTextLeft - absoluteTextLeft),
                    absoluteTextWidth
                );

                this.canvasContext.fillStyle = this.spanTextColor;
                this.canvasContext.fillText(
                    this.fitString(span.name, effectiveTextWidth),
                    effectiveTextLeft,
                    this.top
                        + Math.round(span.absolutePixelPositionY + (this.spanHeightTotal / 2))
                        + 2,
                    effectiveTextWidth
                );

                const durationTextWidth = (this.characterPixelWidth * span.durationText.length);
                if (
                    (this.characterPixelWidth * span.name.length) + durationTextWidth + 1
                    < effectiveTextWidth
                ) {
                    this.canvasContext.fillText(
                        span.durationText,
                        (effectiveTextLeft + effectiveTextWidth) - durationTextWidth,
                        this.top
                            + Math.round(span.absolutePixelPositionY + (this.spanHeightTotal / 2))
                            + 2,
                        durationTextWidth
                    );
                }
            }
        }

        this.scrollBars.render(this.canvasContext);

        // The shade outside the zoom selection goes on before the time line is drawn.
        // The time line clears its own strip first, so the axis stays readable.
        if (this.zoomSelection !== undefined) {
            const left = Math.min(this.zoomSelection.startX, this.zoomSelection.endX);
            const right = Math.max(this.zoomSelection.startX, this.zoomSelection.endX);

            this.canvasContext.fillStyle = this.zoomSelectionShadeColor;
            this.canvasContext.fillRect(0, 0, left, this.canvasElement.height);
            this.canvasContext.fillRect(
                right,
                0,
                this.canvasElement.width - right,
                this.canvasElement.height
            );
        }

        this.canvasContext.clearRect(0, 0, this.canvasElement.width, this.timeLineHeight);
        this.canvasContext.fillStyle = this.timeOffsetTextColor;

        const timeWindowMs = this.canvasElement.width / msToPixels;

        const getTimeText = (timeMs: number) => formatTimeOffset(timeMs, timeWindowMs);

        for (const timeMs of tickTimes) {
            const left = Math.round(this.left + (timeMs * msToPixels));

            this.canvasContext.fillRect(left, 0, 1, this.timeLineHeight);
            this.canvasContext.fillText(getTimeText(timeMs), left + 4, this.timeLineHeight / 2);
        }

        if (this.pointerX >= 0 && !this.minimap.isHot) {
            // A line down the canvas at the pointer, labelled with the time at the pointer.
            this.canvasContext.fillStyle = this.timeLineColor;
            this.canvasContext.fillRect(this.pointerX, 0, 1, this.canvasElement.height);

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
        }

        if (this.zoomSelection !== undefined) {
            this.renderZoomSelectionEdges(this.zoomSelection);
        }

        this.minimap.render(this.canvasContext);

        // The tooltips are drawn last, so that the minimap can't hide them.
        if (this.zoomSelection !== undefined) {
            this.renderZoomSelectionTooltip(this.zoomSelection, msToPixels);
        } else if (this.hotSpan !== undefined) {
            this.renderTooltip(getSpanTooltipLines(this.hotSpan), this.pointerX, this.pointerY);
        }
    }

    /**
     * The times to mark on the time line, in milliseconds from the start of the trace.
     * They are multiples of a round step, so they keep their place in the trace as the view moves.
     */
    private getTickTimes(msToPixels: number): number[] {
        if (!(msToPixels > 0) || !Number.isFinite(msToPixels)) {
            return [];
        }

        const minStepMs = (this.characterPixelWidth * MIN_TICK_SPACING_CHARACTERS) / msToPixels;
        const magnitude = 10 ** Math.floor(Math.log10(minStepMs));
        const stepMs = magnitude * ([1, 2, 5].find(m => magnitude * m >= minStepMs) ?? 10);

        // Starts one tick early, because the label of a tick just off the canvas can still reach onto it.
        const firstIndex = Math.max(0, Math.floor(-this.left / msToPixels / stepMs));
        const lastIndex = Math.floor((this.canvasElement.width - this.left) / msToPixels / stepMs);

        // Past the safe integers, adding one to an index can leave it unchanged, so the loop would never end.
        if (!Number.isSafeInteger(lastIndex)) {
            return [];
        }

        const times: number[] = [];

        for (let index = firstIndex; index <= lastIndex; index++) {
            times.push(index * stepMs);
        }

        return times;
    }

    /**
     * Draws the edges of a zoom selection.
     * render draws the shade outside the edges earlier, under the time line.
     */
    private renderZoomSelectionEdges(selection: ZoomSelection) {
        const left = Math.min(selection.startX, selection.endX);
        const right = Math.max(selection.startX, selection.endX);
        const borderWidth = Math.max(1, Math.round(devicePixelRatioCache));

        this.canvasContext.fillStyle = this.zoomSelectionBorderColor;
        this.canvasContext.fillRect(left, 0, borderWidth, this.canvasElement.height);
        this.canvasContext.fillRect(right - borderWidth, 0, borderWidth, this.canvasElement.height);
    }

    private renderZoomSelectionTooltip(selection: ZoomSelection, msToPixels: number) {
        const left = Math.min(selection.startX, selection.endX);
        const right = Math.max(selection.startX, selection.endX);

        // A selection this narrow doesn't zoom when released, so it gets no tooltip.
        if (right - left < MIN_ZOOM_SELECTION_CSS_PIXELS * devicePixelRatioCache) {
            return;
        }

        // The time window that releasing will zoom to.
        // The zoom limit can widen the window about its centre.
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

    /**
     * Draws tooltip lines beside the pointer, each line on its own background.
     * The first line is two lines below the pointer, so the pointer doesn't cover it.
     */
    private renderTooltip(lines: string[], pointerX: number, pointerY: number) {
        const padding = this.spanInnerPadding * 2;
        const itemHeight = this.fontSize + padding;

        const lineWidths =
            lines.map(line => ((line.length + 2) * this.characterPixelWidth) + padding);

        // The widest line decides which side of the pointer the tooltip goes on,
        // so all the lines stay on the same side.
        const isFlipped = this.getHoverLabelLeft(pointerX, Math.max(...lineWidths)) < pointerX;

        this.canvasContext.textBaseline = "top";

        for (const [index, line] of lines.entries()) {
            const top = pointerY + (itemHeight * (index + 2));
            const width = lineWidths[index]!;
            const left = isFlipped ? pointerX - 1 - width : pointerX + 1;

            this.canvasContext.fillStyle = this.hoverTextBackgroundColor;
            this.canvasContext.fillRect(left, top, width, itemHeight);

            this.canvasContext.fillStyle = this.hoverTextColor;
            this.canvasContext.fillText(
                line,
                left + this.characterPixelWidth - 1,
                top + this.spanInnerPadding
            );
        }
    }

    /**
     * The left edge of a label beside the pointer.
     * The label goes just right of the pointer, or just left when it would run off the canvas.
     */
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
     * Shades the parts of a span that its children cover, so the span's self time stands out.
     * Covered stretches less than a pixel apart are drawn as one.
     * So a span never takes more draws than it is pixels wide.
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

        for (
            let index = 2;
            index < coverage.length && left < this.canvasElement.width;
            index += 2
        ) {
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
     * Works out which clock each span was timed on, and clears the clock offsets.
     * Call this again whenever the attributes that name a clock change.
     * The offsets were solved for the old clock groups, so they no longer apply.
     */
    private updateClockGroups() {
        for (const span of this.spans) {
            // The key includes the attribute name,
            // so two attributes with the same value still give different clock groups.
            let clockGroup = "";

            for (const attributeName of this.clockGroupAttributeNames) {
                const value = span.attributes[attributeName];

                // An attribute sent without a value is null, and names no clock.
                if (value !== undefined && value !== null) {
                    clockGroup = attributeName + "=" + value;
                    break;
                }
            }

            span.clockGroup = clockGroup;
        }

        this.clockOffsetsByGroup = undefined;
    }

    /**
     * Sets each span's adjusted times, then recalculates everything that depends on them.
     * The adjusted times include the clock offsets only while clock skew is being adjusted.
     */
    private updateSpanTimes() {
        // The offsets are solved only when first needed,
        // so a trace whose clock skew is never adjusted never pays for solving them.
        const offsets = this.adjustClockSkew
            ? this.clockOffsetsByGroup ??= solveClockOffsets(this.spans)
            : undefined;

        for (const span of this.spans) {
            const offsetMs = offsets?.get(span.clockGroup) ?? 0;

            span.adjustedStartTimeMs = span.startTimeMs + offsetMs;
            span.adjustedEndTimeMs = span.endTimeMs + offsetMs;
        }

        this.spans.sort(compareSpanStarts);

        // Rebuilding the children from the sorted spans keeps each list in start order.
        // Arranging and the self time both rely on that order.
        // An offset can move one sibling past another, so the lists are rebuilt every time.
        // The cached self time depends on the children, so it is cleared too.
        for (const span of this.spans) {
            span.children.length = 0;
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
        this.canvasElement.removeEventListener(
            "lostpointercapture",
            this.canvasElement_lostpointercapture
        );
        this.canvasElement.removeEventListener("transitionend", this.canvasElement_transitionend);
        window.removeEventListener("keydown", this.window_keydown);
        window.removeEventListener("keyup", this.window_keyup);

        this.stopViewAnimation();
        this.minimap.dispose();
        this.resizeObserver.disconnect();
        this.devicePixelRatioQuery?.removeEventListener("change", this.devicePixelRatio_changed);
    }
}

/**
 * Returns the view part way from one view to another.
 * Zoom is interpolated geometrically,
 * about the one content position that sits at the same screen x in both views.
 * That way, everything on screen moves steadily in one direction.
 * Interpolating left linearly against a geometric zoom would swing the target off screen and back.
 */
function interpolateView(
    from: ViewState,
    to: ViewState,
    canvasWidth: number,
    progress: number
): ViewState {
    const top = from.top + ((to.top - from.top) * progress);
    const zoomChange = to.zoomRatio / from.zoomRatio;

    // With no change of zoom there is no fixed point, only a pan.
    if (Math.abs(zoomChange - 1) < 1e-9) {
        return {
            zoomRatio: to.zoomRatio,
            left: from.left + ((to.left - from.left) * progress),
            top,
        };
    }

    const fixedContentPosition =
        (from.left - to.left) / (canvasWidth * (to.zoomRatio - from.zoomRatio));
    const fixedX = from.left + (fixedContentPosition * canvasWidth * from.zoomRatio);
    const zoomRatio = from.zoomRatio * (zoomChange ** progress);

    return { zoomRatio, left: fixedX - (fixedContentPosition * canvasWidth * zoomRatio), top };
}

function easeOutCubic(progress: number): number {
    return 1 - ((1 - progress) ** 3);
}

/**
 * Formats a time on the axis.
 * The unit suits the width of the time window rather than the time itself,
 * so every label in a window uses the same unit.
 */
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

/**
 * The tooltip lines for a span.
 * A span without children has no self time line, because its self time would repeat the total.
 */
function getSpanTooltipLines(span: SpanItem): string[] {
    const lines = [span.name, `Total: ${span.durationText}`];

    if (span.children.length > 0) {
        lines.push(`Self: ${getSelfTimeText(span)}`);
    }

    return lines;
}

/**
 * Orders spans by start time, and spans that start together by their order in the source.
 * A stable sort leaves ties in the order that they were already in.
 * A resort starts from a different order than a first load,
 * so without the tiebreak the two would arrange ties differently.
 */
function compareSpanStarts(a: SpanItem, b: SpanItem): number {
    return (a.adjustedStartTimeMs - b.adjustedStartTimeMs) || (a.sourceIndex - b.sourceIndex);
}

/**
 * Whether a span overruns its parent by ending after it.
 * Only a span timed on its parent's clock can overrun the parent.
 * A server span often outlasts the client call that it answers.
 * Sometimes clock skew causes that,
 * and sometimes the server finishes its response after the client stopped timing.
 * Setting the server span aside would place most of the call's work away from the call.
 */
function isOverrunningParent(span: SpanItem, parent: SpanItem): boolean {
    return span.clockGroup === parent.clockGroup
        && span.adjustedEndTimeMs > parent.adjustedEndTimeMs;
}

/** Returns the index of the first row below the span and its childrenDepth. */
function getSubtreeEndRowIndex(span: SpanItem): number {
    return span.rowIndex + span.childrenDepth + 1;
}

/**
 * Returns the index at which a span goes in a row held in start order.
 * Returns -1 if the span overlaps a span already in the row.
 * Spans in a row never overlap, so the row is in end order too.
 * The binary search runs on end times.
 */
function findRowGap(rowSpans: readonly SpanItem[], span: SpanItem): number {
    let low = 0;
    let high = rowSpans.length;

    while (low < high) {
        const middle = (low + high) >>> 1;

        if (rowSpans[middle]!.adjustedEndTimeMs > span.adjustedStartTimeMs) {
            high = middle;
        } else {
            low = middle + 1;
        }
    }

    return low < rowSpans.length && rowSpans[low]!.adjustedStartTimeMs < span.adjustedEndTimeMs
        ? -1
        : low;
}

/**
 * Returns the first row index, from firstRowIndex on,
 * at which a block of rows can be laid over the rows without overlapping any span.
 */
function findBlockRowIndex(
    rows: readonly SpanItem[][],
    blockRows: readonly SpanItem[][],
    firstRowIndex: number
): number {
    for (let rowIndex = firstRowIndex; ; rowIndex++) {
        const isFree = blockRows.every((blockRowSpans, offset) => {
            const rowSpans = rows[rowIndex + offset];

            return rowSpans === undefined || blockRowSpans.every(s => findRowGap(rowSpans, s) >= 0);
        });

        if (isFree) {
            return rowIndex;
        }
    }
}

function* getSpansDepthFirst(span: SpanItem): Generator<SpanItem, void, unknown> {
    yield span;

    for (const child of span.children) {
        yield* getSpansDepthFirst(child);
    }
}

/**
 * Solves the offset to add to each clock's span times, so that no child starts before its parent.
 * Separate processes don't share a clock, so a child's recorded start can land before its parent's.
 * Each clock is taken to be off by a constant.
 * Then each parent-child edge that crosses two clocks gives one constraint:
 * offset[child] - offset[parent] >= parentStart - childStart.
 * Relaxing the constraints until no offset changes is Bellman-Ford.
 * Constraints that contradict each other are still unsatisfied when the passes run out,
 * so row placement can't assume that every child starts after its parent.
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

    // Keyed by parent group, then by child group.
    // A single string key would need a separator that no attribute value can contain.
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

        // Only the tightest constraint between two clocks is kept.
        // Satisfying it satisfies the others.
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

    // Only the differences between offsets matter.
    // Rebasing them so the smallest is zero keeps every span at or after its recorded time.
    // The smallest is found with a loop,
    // because spreading a trace with a lot of clocks into Math.min overflows the stack.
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

/**
 * Splits a CSS list on its commas, but not on commas inside functions such as rgb().
 * Returns the trimmed items, leaving out empty ones.
 */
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

function getAncestors(span?: SpanItem): Set<SpanItem> {
    const ancestors = new Set<SpanItem>();

    let current = span?.parent;
    while (current !== undefined) {
        ancestors.add(current);
        current = current.parent;
    }

    return ancestors;
}

/** A shift+drag in progress, in canvas device pixels. */
interface ZoomSelection {
    readonly pointerId: number;
    readonly startX: number;
    endX: number;
    pointerY: number;
}

/**
 * How far a sweep has got through a list of siblings.
 * running holds the placed siblings that the sweep has passed and that are still running.
 * With SpanGrouping.All, a sibling laid out as a block is running until the last span in its block ends.
 */
interface SiblingSweep {
    nextIndex: number;
    running: SpanItem[];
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
