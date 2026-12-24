import { createCheckbox } from "./checkBoxComponent.ts";
import { createCopyableValueElement } from "./copyValueComponent.ts";
import { formatAttributeValue, formatCount, formatDuration, formatPercentage, formatTime } from "./localValueFormatting.ts";
import { getSelfTimeText } from "./selfTime.ts";
import {
    getSpanKindName,
    StatusCode,
    type AttributeValue,
    type SpanColorGroup,
    type SpanItem,
    type SpanLink,
} from "./types.ts";
import {
    buildUrlWithAddedFilterValue,
    buildUrlWithSelectedSpan,
    queryOptionNames,
    writeUrlParameter,
} from "./urlState.ts";

const HIDE_ICON = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
    <path d="M10.7 5.1A10.9 10.9 0 0 1 12 5c6.5 0 10 7 10 7a19.9 19.9 0 0 1-3.1 4.2" />
    <path d="M6.2 6.7A19.7 19.7 0 0 0 2 12s3.5 7 10 7a10.6 10.6 0 0 0 4.5-1" />
    <path d="M9.9 9.9a3 3 0 0 0 4.2 4.2" />
    <path d="m2 2 20 20" />
</svg>`;

// The largest error in the difference between two epoch times in milliseconds.
const EPOCH_MS_PRECISION = 0.0005;

const EXPANDED_VALUES_CLASS_NAME = "expanded-values";

export interface SpanDetailsSettings {
    readonly hiddenAttributeNames: Set<string>;

    /** Whether every value is shown in full, rather than the hovered one alone. */
    readonly expandValues: boolean;

    /** The attribute that spans are coloured by, which is the heading of the legend. */
    readonly spanColorSelector: string;

    /** The URL of a span name's page, with {name} standing in for the span name. Span names are plain text when the template is unset. */
    readonly spanNameHrefTemplate?: string;

    /**
     * The URL of a linked span's trace, with no span selected.
     * {traceId} stands in for the trace's id.
     * The link to the span itself uses the same URL with the span selected.
     * The ids in span links are plain text when the template is unset.
     */
    readonly linkedTraceHrefTemplate?: string;

    /** The longest each span name has taken anywhere, which is what the performance figure is a share of. */
    readonly maxSpanDurationMsByName?: Record<string, number>;
}

export class SpanDetailsComponent {

    private readonly root: HTMLElement;

    private span?: SpanItem;
    private traceStartMs = 0;
    private settings: SpanDetailsSettings = {
        hiddenAttributeNames: new Set(),
        expandValues: true,
        spanColorSelector: "",
    };

    private colorGroups: readonly SpanColorGroup[] = [];

    public constructor(root: HTMLElement) {
        this.root = root;
    }

    public setSettings(settings: SpanDetailsSettings) {
        this.settings = settings;

        this.render();
    }

    public setTraceStartMs(value: number) {
        this.traceStartMs = value;
    }

    public setSpan(span?: SpanItem) {
        this.span = span;

        this.render();
    }

    public setColorGroups(groups: readonly SpanColorGroup[]) {
        this.colorGroups = [...groups].sort(
            (a, b) =>
                Number(a.otherValueCount !== undefined) - Number(b.otherValueCount !== undefined)
                || b.spanCount - a.spanCount
        );

        if (this.span === undefined) {
            this.render();
        }
    }

    private render() {
        const focusedElement = document.activeElement;
        const isWrapValuesFocused = focusedElement !== null && focusedElement === this.wrapValuesInput;

        this.renderContent();

        // Rendering can replace the checkbox, so using it from the keyboard would otherwise lose the focus.
        if (isWrapValuesFocused) {
            this.wrapValuesInput?.focus();
        }
    }

    private get wrapValuesInput(): HTMLInputElement | null {
        return this.root.querySelector<HTMLInputElement>(".wrap-values input");
    }

    private renderContent() {
        this.root.classList.toggle(
            EXPANDED_VALUES_CLASS_NAME,
            this.settings.expandValues
        );

        const newSections = this.span === undefined
            ? this.createOverview()
            : this.createSpanSections(this.span);
        const oldSections = [...this.root.children];

        // An unchanged section is left in place, because replacing it would clear any text selected in it.
        for (const [index, section] of newSections.entries()) {
            const oldSection = oldSections[index];

            if (oldSection === undefined) {
                this.root.append(section);
            } else if (!oldSection.isEqualNode(section)) {
                oldSection.replaceWith(section);
            }
        }

        for (const section of oldSections.slice(newSections.length)) {
            section.remove();
        }

        // The checkbox is set after every render, because its section can be left in place when the setting has changed.
        // isEqualNode doesn't compare whether a checkbox is checked.
        if (this.wrapValuesInput !== null) {
            this.wrapValuesInput.checked = this.settings.expandValues;
        }
    }

    private createSpanSections(span: SpanItem): HTMLElement[] {
        const sections = [this.createHeader(span), this.createStatsList(span)];

        if (span.statusMessage !== undefined && span.statusMessage !== null && span.statusMessage !== "") {
            const message = document.createElement("div");
            message.className = "status-message";
            message.classList.toggle("error", span.statusCode === StatusCode.Error);
            message.append(createCopyableValueElement(span.statusMessage));

            sections.push(message);
        }

        sections.push(this.createSpanList(span));

        if (span.events.length > 0) {
            const heading = document.createElement("h2");
            heading.textContent = "Events";

            sections.push(heading, createItemList(span.events.map(e => this.createEventList(e))));
        }

        if (span.links !== undefined && span.links.length > 0) {
            const heading = document.createElement("h2");
            heading.textContent = "Links";

            sections.push(heading, createItemList(span.links.map(l => this.createSpanLinkList(l))));
        }

        return sections;
    }

    /** What the panel shows while no span is active: which spans each colour stands for. */
    private createOverview(): HTMLElement[] {
        if (this.colorGroups.length === 0) {
            return [];
        }

        const tip = document.createElement("p");
        tip.className = "tip";
        tip.textContent = "Hover over a span to see its details, or click it to keep them here.";

        const heading = document.createElement("h2");
        heading.textContent = this.settings.spanColorSelector;

        const legend = document.createElement("ul");
        legend.className = "legend";
        legend.append(...this.colorGroups.map(createLegendItem));

        return [tip, heading, legend];
    }

    private createHeader(span: SpanItem): HTMLElement {
        const container = document.createElement("div");
        container.className = "span-header";

        const nameHref = this.settings.spanNameHrefTemplate?.replace("{name}", encodeURIComponent(span.name));

        const name = document.createElement("h2");
        name.className = "name";
        name.append(
            createCopyableValueElement(
                span.name,
                nameHref === undefined ? undefined : createLink(span.name, nameHref)
            )
        );

        const commands = document.createElement("div");
        commands.className = "span-commands";
        commands.append(
            createHideSpansButton(
                "Hide span",
                buildUrlWithAddedFilterValue(queryOptionNames.hiddenSpanIds, span.id)
            ),
            createHideSpansButton(
                "Hide all with this name",
                buildUrlWithAddedFilterValue(queryOptionNames.hiddenSpanNames, span.name)
            ),
            this.createWrapValuesCheckbox()
        );

        container.append(name, commands);

        return container;
    }

    private createWrapValuesCheckbox(): HTMLElement {
        const checkbox = createCheckbox(
            "Wrap long values",
            checked => writeUrlParameter(queryOptionNames.expandSpanValues, checked ? undefined : "false")
        );

        checkbox.root.classList.add("wrap-values");
        checkbox.root.title = "When this is off, each value is cut to one line until you hover over it.";

        return checkbox.root;
    }

    private createStatsList(span: SpanItem): HTMLElement {
        const list = document.createElement("dl");
        list.className = "span-stats";

        const stats = [
            createRow("Duration", "duration", span.durationText),
            ...(span.children.length > 0 ? [createRow("Self time", "duration", getSelfTimeText(span))] : []),
            createRow("Start", "duration", formatDuration(span.adjustedStartTimeMs - this.traceStartMs)),
            ...(this.settings.maxSpanDurationMsByName === undefined
                ? []
                : [createRow("Of slowest", "performance", this.getPerformanceText(span))]),
            createRow("Kind", "kind", getSpanKindName(span.kind)),
        ];

        for (const row of stats) {
            const stat = document.createElement("div");
            stat.append(...row);
            list.append(stat);
        }

        return list;
    }

    private createSpanList(span: SpanItem): HTMLElement {
        const list = document.createElement("dl");
        list.className = "span-info";

        if (span.parent !== undefined) {
            list.append(...createRow("Parent", "parent", span.parent.name));
        }

        const attributeNames = Object.keys(span.attributes)
            .filter(k => !this.settings.hiddenAttributeNames.has(k))
            .sort((a, b) => a.localeCompare(b));

        for (const name of attributeNames) {
            list.append(...this.createAttributeRow(name, span.attributes[name]));
        }

        return list;
    }

    private createEventList(spanEvent: SpanItem["events"][number]): HTMLElement {
        const list = document.createElement("dl");
        list.className = "event span-info";

        list.append(
            ...createRow("Name", "name", spanEvent.name),
            ...createRow("Time", "time", formatTime(spanEvent.time))
        );

        // Deliberately not sorted: an event's attributes read best in the order the exporter wrote them.
        for (const [name, value] of Object.entries(spanEvent.attributes)) {
            if (this.settings.hiddenAttributeNames.has(name)) {
                continue;
            }

            list.append(...this.createAttributeRow(name, value));
        }

        return list;
    }

    private createSpanLinkList(spanLink: SpanLink): HTMLElement {
        const list = document.createElement("dl");
        list.className = "link span-info";

        const { traceId, spanId } = spanLink;

        const traceHref = traceId === null
            ? undefined
            : this.settings.linkedTraceHrefTemplate?.replace("{traceId}", encodeURIComponent(traceId));

        list.append(
            ...createRow(
                "Trace",
                "trace-id",
                traceId ?? "(not recorded)",
                traceId === null || traceHref === undefined ? undefined : createLink(traceId, traceHref)
            ),
            ...createRow(
                "Span",
                "span-id",
                spanId ?? "(not recorded)",
                spanId === null || traceHref === undefined
                    ? undefined
                    : createLink(spanId, buildUrlWithSelectedSpan(traceHref, spanId))
            )
        );

        for (const [name, value] of Object.entries(spanLink.attributes)) {
            if (this.settings.hiddenAttributeNames.has(name)) {
                continue;
            }

            list.append(...this.createAttributeRow(name, value));
        }

        return list;
    }

    private createAttributeRow(name: string, value: AttributeValue | undefined): [HTMLElement, HTMLElement] {
        const key = document.createElement("dt");
        key.className = "key";
        key.append(name, createHideAttributeButton(name));

        const cell = document.createElement("dd");
        cell.className = "value";
        cell.append(createCopyableValueElement(formatAttributeValue(value)));

        return [key, cell];
    }

    /**
     * How this span compares to the slowest one of its name the host has ever seen, as a percentage. Only
     * the host can know that, so the figure is simply absent when it did not supply the numbers.
     */
    private getPerformanceText(span: SpanItem): string {
        const maxDurationMs = this.settings.maxSpanDurationMsByName?.[span.name];

        if (maxDurationMs === undefined || maxDurationMs <= 0) {
            return "";
        }

        const durationMs = span.endTimeMs - span.startTimeMs;

        // The span's times are epoch milliseconds in doubles, so the slowest span can come out just short of the longest.
        return formatPercentage(
            maxDurationMs - durationMs < EPOCH_MS_PRECISION ? 1 : durationMs / maxDurationMs
        );
    }
}

function createItemList(items: readonly HTMLElement[]): HTMLElement {
    const list = document.createElement("ul");
    list.className = "items";

    // Safari can stop telling screen readers that this is a list, because its CSS removes the bullets.
    // The explicit role prevents that.
    list.setAttribute("role", "list");

    for (const item of items) {
        const element = document.createElement("li");
        element.append(item);
        list.append(element);
    }

    return list;
}

function getLegendText(group: SpanColorGroup): string {
    if (group.otherValueCount !== undefined) {
        return group.otherValueCount === 1
            ? "1 other value"
            : `${formatCount(group.otherValueCount)} other values`;
    }

    return formatAttributeValue(group.value) || "(none)";
}

function createLegendItem(group: SpanColorGroup): HTMLElement {
    const swatch = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    const square = document.createElementNS("http://www.w3.org/2000/svg", "rect");
    square.setAttribute("width", "100%");
    square.setAttribute("height", "100%");
    square.setAttribute("fill", group.color);
    swatch.append(square);

    const text = getLegendText(group);

    const value = document.createElement("span");
    value.className = "text";
    value.title = text;
    value.textContent = text;

    const count = document.createElement("span");
    count.className = "count";
    count.textContent = formatCount(group.spanCount);

    const item = document.createElement("li");
    item.append(swatch, value, count);

    return item;
}

function createRow(label: string, valueClass: string, value: string, content?: Node): [HTMLElement, HTMLElement] {
    const key = document.createElement("dt");
    key.textContent = label;

    const cell = document.createElement("dd");
    cell.className = valueClass;
    cell.append(createCopyableValueElement(value, content));

    return [key, cell];
}

function createLink(text: string, href: string): HTMLAnchorElement {
    const link = document.createElement("a");
    link.href = href;
    link.textContent = text;

    return link;
}

function createHideSpansButton(text: string, href: string): HTMLAnchorElement {
    const button = document.createElement("a");
    button.className = "command-button";
    button.href = href;
    button.innerHTML = HIDE_ICON;
    button.append(text);

    return button;
}

function createHideAttributeButton(name: string): HTMLAnchorElement {
    const button = document.createElement("a");
    button.className = "icon-button hide-button";
    button.title = "Hide attribute";
    button.href = buildUrlWithAddedFilterValue(queryOptionNames.hiddenAttributeNames, name);
    button.innerHTML = HIDE_ICON;

    return button;
}
