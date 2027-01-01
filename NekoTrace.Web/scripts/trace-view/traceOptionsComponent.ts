import { createCheckbox, type CheckBoxComponent } from "./checkBoxComponent.ts";
import { createDropDown, type DropDownComponent } from "./dropDownComponent.ts";
import type { SpanData } from "./types.ts";
import {
    DEFAULT_SPAN_GROUPING,
    queryOptionNames,
    SpanGrouping,
    writeUrlParameter,
    type TraceViewOptions,
} from "./urlState.ts";

export class TraceOptionsComponent {

    private readonly spanGroupingComponent: DropDownComponent<SpanGrouping>;
    private readonly adjustClockSkewComponent: CheckBoxComponent;
    private readonly highlightSelfTimeComponent: CheckBoxComponent;
    private readonly showMinimapComponent: CheckBoxComponent;
    private readonly colorSelectorComponent: ColorSelectorComponent;

    public constructor(root: HTMLElement, getSpans: () => readonly SpanData[]) {
        this.spanGroupingComponent = createDropDown<SpanGrouping>(
            "Span grouping",
            [
                {
                    value: SpanGrouping.None,
                    text: "None",
                    description: "puts each span in the first row below its parent that has room",
                },
                {
                    value: SpanGrouping.Contained,
                    text: "Contained",
                    description: "keeps spans near their parent, except those that outlast it",
                },
                {
                    value: SpanGrouping.All,
                    text: "All",
                    description: "keeps every span near its parent, which can take more rows",
                },
            ],
            value => writeUrlParameter(
                queryOptionNames.groupSpans,
                value === DEFAULT_SPAN_GROUPING ? undefined : value
            )
        );

        this.adjustClockSkewComponent = createCheckbox(
            "Adjust clock skew",
            checked => writeUrlParameter(queryOptionNames.adjustClockSkew, checked ? undefined : "false")
        );

        this.highlightSelfTimeComponent = createCheckbox(
            "Highlight self time",
            checked => writeUrlParameter(queryOptionNames.highlightSelfTime, checked ? "true" : undefined)
        );

        this.showMinimapComponent = createCheckbox(
            "Minimap",
            checked => writeUrlParameter(queryOptionNames.showMinimap, checked ? undefined : "false")
        );

        this.colorSelectorComponent = new ColorSelectorComponent(getSpans);

        root.append(
            createHint(),
            this.showMinimapComponent.root,
            this.spanGroupingComponent.root,
            this.adjustClockSkewComponent.root,
            this.highlightSelfTimeComponent.root,
            this.colorSelectorComponent.root
        );
    }

    public setOptions(
        options: TraceViewOptions,
        spanColorSelector: string,
        defaultSpanColorSelector: string
    ) {
        this.colorSelectorComponent.setValue(spanColorSelector, defaultSpanColorSelector);
        this.spanGroupingComponent.setValue(options.spanGrouping);
        this.adjustClockSkewComponent.input.checked = options.adjustClockSkew;
        this.highlightSelfTimeComponent.input.checked = options.highlightSelfTime;
        this.showMinimapComponent.input.checked = options.showMinimap;
    }
}

// Numbers the suggestion lists, because a page with several viewers needs a different id for each.
let suggestionsCount = 0;

class ColorSelectorComponent {

    public readonly root: HTMLElement;

    private readonly input: HTMLInputElement;
    private defaultValue = "";

    public constructor(getSpans: () => readonly SpanData[]) {
        this.root = document.createElement("label");
        this.root.className = "inline-control color-selector";

        const caption = document.createElement("span");
        caption.textContent = "Color by";

        const suggestions = document.createElement("datalist");
        suggestions.id = `neko-trace-color-selector-suggestions-${++suggestionsCount}`;

        this.input = document.createElement("input");
        this.input.setAttribute("list", suggestions.id);
        this.input.spellcheck = false;

        // Collecting the attribute names reads every span, so it waits until someone wants the suggestions.
        this.input.addEventListener("focus", () => {
            suggestions.replaceChildren(...getAttributeNames(getSpans()).map(name => new Option(name)));

            // A browser only suggests names that match the current value.
            // Selecting the value lets the viewer type over it to see other names.
            this.input.select();
        });

        this.input.addEventListener("change", () => {
            const value = this.input.value.trim();

            writeUrlParameter(
                queryOptionNames.spanColorSelector,
                value === "" || value === this.defaultValue ? undefined : value
            );
        });

        this.root.append(caption, this.input, suggestions);
    }

    public setValue(value: string, defaultValue: string) {
        this.input.value = value;
        this.defaultValue = defaultValue;
    }
}

function getAttributeNames(spans: readonly SpanData[]): string[] {
    const names = new Set<string>();

    for (const span of spans) {
        for (const name in span.attributes) {
            names.add(name);
        }
    }

    return [...names].sort((a, b) => a.localeCompare(b));
}

const HELP_ICON = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
    <circle cx="12" cy="12" r="10" />
    <path d="M9.1 9a3 3 0 0 1 5.8 1c0 2-3 2.5-3 4.2M12 17.5v.01" />
</svg>`;

const TIPS = [
    "Click and drag to pan.",
    "<code>MouseWheel</code> to zoom in and out.",
    "<code>Alt + MouseWheel</code> to scroll vertically.",
    "<code>Alt + Shift + MouseWheel</code> to scroll horizontally.",
    "<code>Shift</code> + click and drag to zoom to a time range. <code>Escape</code> or releasing <code>Shift</code> cancels.",
    "Double click to reset zoom and location.",
    "Click or drag on the minimap to move the view. <code>Shift</code> + drag and double click also work on the minimap.",
];

function createHint(): HTMLElement {
    const hint = document.createElement("hint");

    const icon = document.createElement("hint-icon");
    icon.innerHTML = HELP_ICON;

    const content = document.createElement("hint-content");
    content.innerHTML = `<h2>Tips</h2><ul>${TIPS.map(t => `<li>${t}</li>`).join("")}</ul>`;

    hint.append(icon, content);

    return hint;
}
