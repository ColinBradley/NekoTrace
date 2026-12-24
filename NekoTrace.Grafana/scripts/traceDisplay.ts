// Importing index.ts also defines the viewer's custom element, so a type-only import isn't enough.
import {
    ELEMENT_NAME,
    SPAN_LINK_HREF_ATTRIBUTE_NAME,
    type TraceViewElement,
} from "../../NekoTrace.Web/scripts/trace-view/index.ts";
import { isDefaultView, setIsDefaultView } from "./defaultView.ts";
import type { GrafanaData, GrafanaRuntime, GrafanaTheme } from "./grafana.ts";
import { findKeptSpans } from "./latestTrace.ts";
import { buildSpanLinkUrlTemplate } from "./routes.ts";
import { fetchSpans } from "./tempoTrace.ts";
import { buildThemeStyles } from "./theme.ts";
import { showTraceSummary } from "./traceSummary.ts";
import type { SpanData } from "../../NekoTrace.Web/scripts/trace-view/types.ts";

export interface TraceDisplayHost {
    readonly data: GrafanaData;
    readonly runtime: GrafanaRuntime;

    /** Elements for the end of the header, such as a link to another view of the trace. */
    readonly actions: readonly HTMLElement[];
}

/**
 * The trace viewer, below a header that holds the trace's summary and controls.
 * The viewer is the same custom element that NekoTrace's web app uses.
 */
export class TraceDisplay {

    private readonly host: TraceDisplayHost;
    private readonly container: HTMLElement;

    private readonly themeElement = document.createElement("style");
    private readonly summary = document.createElement("dl");
    private readonly message = document.createElement("div");
    private readonly viewElement = document.createElement(ELEMENT_NAME) as TraceViewElement;

    /**
     * The URL path that this display's trace was opened at.
     * The path can change, because the trace page uses the same display when a span link leads to another trace.
     */
    private pathname = location.pathname;

    private dataSourceUid?: string;
    private theme?: GrafanaTheme;
    private loading?: AbortController;
    private isDisposed = false;

    public constructor(container: HTMLElement, host: TraceDisplayHost) {
        this.container = container;
        this.host = host;

        this.message.className = "nekotrace-message";
        this.message.setAttribute("role", "status");

        const header = document.createElement("header");
        header.className = "nekotrace-header";
        header.append(this.summary, this.createDefaultViewControl(), ...host.actions);

        container.append(this.themeElement, header, this.message, this.viewElement);

        window.addEventListener("locationchange", this.window_locationchange);
        window.addEventListener("popstate", this.window_popstate);
    }

    public setTheme(theme: GrafanaTheme) {
        if (theme === this.theme) {
            return;
        }

        this.theme = theme;
        this.themeElement.textContent = buildThemeStyles(theme);

        this.viewElement.reloadStyle();

        // The canvas can't draw with a web font until the font has loaded.
        void document.fonts.load("14px " + theme.typography.fontFamilyMonospace).then(() => {
            if (!this.isDisposed) {
                this.viewElement.reloadStyle();
            }
        });
    }

    public dispose() {
        this.isDisposed = true;
        this.loading?.abort();

        window.removeEventListener("locationchange", this.window_locationchange);
        window.removeEventListener("popstate", this.window_popstate);

        this.container.replaceChildren();
    }

    /**
     * Loads and shows a trace.
     * The result is the name of the trace's root span, or undefined when there is no trace to show.
     * A later call, or a call to dispose, cancels the load.
     */
    public async load(traceId: string, dataSourceUid: string | undefined): Promise<string | undefined> {
        this.loading?.abort();
        this.pathname = location.pathname;

        const loading = this.loading = new AbortController();

        this.showMessage("Loading trace\u2026");

        try {
            const { runtime, data } = this.host;

            if (dataSourceUid === undefined) {
                throw new Error("Grafana has no Tempo data source.");
            }

            const keptSpans = findKeptSpans(dataSourceUid, traceId);

            if (keptSpans !== undefined) {
                return this.show(keptSpans, dataSourceUid);
            }

            const dataSource = await runtime.getDataSourceSrv().get(dataSourceUid);
            const spans = await fetchSpans(dataSource, traceId, data.getDefaultTimeRange(), loading.signal);

            loading.signal.throwIfAborted();

            if (spans.length === 0) {
                this.showMessage(`${dataSource.name} has no trace with the id ${traceId}.`);
                return undefined;
            }

            return this.show(spans, dataSourceUid);
        } catch (error) {
            if (!loading.signal.aborted) {
                // Grafana's request errors aren't Error instances.
                const { message, data } = error as { message?: string; data?: { message?: string } };

                this.showMessage(`Couldn't load the trace. ${data?.message ?? message ?? ""}`);
            }

            return undefined;
        }
    }

    /**
     * Shows a trace's spans.
     * The given data source is the one that the spans came from.
     * Span links open their traces from the same data source.
     * The result is the name of the trace's root span, or undefined when no root span is found.
     */
    public show(spans: SpanData[], dataSourceUid: string): string | undefined {
        this.dataSourceUid = dataSourceUid;
        this.updateSpanLinkUrls();

        this.message.hidden = true;
        this.viewElement.hidden = false;
        this.viewElement.trace = { spans };
        showTraceSummary(this.summary, spans);

        const spanIds = new Set(spans.map(s => s.id));
        const root = spans.find(s => s.parentSpanId === undefined)
            ?? spans.find(s => !spanIds.has(s.parentSpanId!));

        return root?.name;
    }

    public showMessage(text: string) {
        this.message.textContent = text;
        this.message.hidden = false;
        this.viewElement.hidden = true;
        showTraceSummary(this.summary, []);
    }

    private readonly window_popstate = () => this.updateSpanLinkUrls();

    private readonly window_locationchange = () => {
        this.updateSpanLinkUrls();

        // When Grafana navigates, this event arrives before Grafana has recorded the new location.
        // The microtask runs after Grafana has recorded it.
        queueMicrotask(() => {
            if (!this.isDisposed) {
                this.reportUrl();
            }
        });
    };

    /**
     * Tells Grafana about a URL change that the viewer made.
     * The viewer writes the URL itself, so otherwise Grafana would build links from an old URL.
     */
    private reportUrl() {
        const { locationService, config } = this.host.runtime;
        const known = locationService.getLocation();

        if (
            location.pathname !== this.pathname
            || location.pathname + location.search === config.appSubUrl + known.pathname + known.search
        ) {
            return;
        }

        locationService.replace(location.pathname.substring(config.appSubUrl.length) + location.search + location.hash);
    }

    /** Keeps the viewer's current options in the URLs of span links. */
    private updateSpanLinkUrls() {
        if (this.dataSourceUid === undefined) {
            return;
        }

        const template = this.host.runtime.config.appSubUrl
            + buildSpanLinkUrlTemplate(this.dataSourceUid, new URLSearchParams(location.search));

        // Setting the attribute redraws the detail panel, even when the value is the same.
        if (this.viewElement.getAttribute(SPAN_LINK_HREF_ATTRIBUTE_NAME) !== template) {
            this.viewElement.setAttribute(SPAN_LINK_HREF_ATTRIBUTE_NAME, template);
        }
    }

    private createDefaultViewControl(): HTMLElement {
        const label = document.createElement("label");
        label.title = "When this is on, Grafana shows traces in NekoTrace's viewer.";

        const input = document.createElement("input");
        input.type = "checkbox";
        input.checked = isDefaultView();
        input.addEventListener("change", () => setIsDefaultView(input.checked));

        label.append(input, "Use NekoTrace by default");

        return label;
    }
}
