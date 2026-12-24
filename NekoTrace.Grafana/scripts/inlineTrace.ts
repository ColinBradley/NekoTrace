import type { GrafanaData, GrafanaRuntime, GrafanaSpan, GrafanaTheme } from "./grafana.ts";
import { keepTrace } from "./latestTrace.ts";
import { buildTraceUrl } from "./routes.ts";
import { readGrafanaSpans } from "./tempoTrace.ts";
import { TraceDisplay } from "./traceDisplay.ts";
import { queryOptionNames } from "../../NekoTrace.Web/scripts/trace-view/urlState.ts";

export interface InlineTraceHost {
    readonly data: GrafanaData;
    readonly runtime: GrafanaRuntime;
    readonly traceId: string;
    readonly dataSourceUid: string;

    showGrafanaView(): void;
}

// An empty panel shorter than this takes the height of its contents, as Explore's panels do.
const MIN_FIXED_HEIGHT_PX = 100;

/**
 * Shows a trace in NekoTrace's viewer, inside the element that holds Grafana's own view.
 * The caller must hide Grafana's view first, because the constructor measures the element without that view in it.
 */
export class InlineTrace {

    private readonly host: InlineTraceHost;
    private readonly container = document.createElement("div");
    private readonly display: TraceDisplay;
    private readonly pathname = location.pathname;

    public constructor(parent: HTMLElement, host: InlineTraceHost) {
        this.host = host;

        const pageLink = document.createElement("a");
        pageLink.textContent = "Full page";
        pageLink.href = host.runtime.config.appSubUrl + buildTraceUrl(host.traceId, host.dataSourceUid);

        const grafanaButton = document.createElement("button");
        grafanaButton.type = "button";
        grafanaButton.textContent = "Grafana view";
        grafanaButton.addEventListener("click", () => host.showGrafanaView());

        this.container.className = "nekotrace-page nekotrace-inline";
        this.container.classList.toggle("nekotrace-own-height", parent.clientHeight < MIN_FIXED_HEIGHT_PX);
        parent.append(this.container);

        this.display = new TraceDisplay(
            this.container,
            {
                data: host.data,
                runtime: host.runtime,
                actions: [pageLink, grafanaButton],
                isOnPage: () => this.isOnPage,
            }
        );
    }

    public show(grafanaSpans: readonly GrafanaSpan[]) {
        const spans = readGrafanaSpans(grafanaSpans);

        keepTrace(this.host.dataSourceUid, this.host.traceId, spans);
        this.display.show(this.host.traceId, spans, this.host.dataSourceUid);
    }

    public setTheme(theme: GrafanaTheme) {
        this.display.setTheme(theme);
    }

    private get isOnPage(): boolean {
        return location.pathname === this.pathname;
    }

    public dispose() {
        this.display.dispose();
        this.container.remove();

        // Removes the viewer's options from the URL, because they would otherwise apply to the next trace that this page shows.
        // The microtask runs after Grafana has recorded any new location.
        queueMicrotask(() => {
            // After a move to another page, the options in the URL belong to that page.
            if (this.isOnPage) {
                this.host.runtime.locationService.partial(
                    Object.fromEntries(Object.values(queryOptionNames).map(name => [name, null])),
                    true
                );
            }
        });
    }
}
