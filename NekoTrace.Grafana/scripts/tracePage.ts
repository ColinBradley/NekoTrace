import { keepInGrafanaView } from "./defaultView.ts";
import type { GrafanaData, GrafanaRuntime, GrafanaTheme } from "./grafana.ts";
import { buildExploreUrl, readTraceRoute } from "./routes.ts";
import { TraceDisplay } from "./traceDisplay.ts";

export interface TracePageHost {
    readonly data: GrafanaData;
    readonly runtime: GrafanaRuntime;

    /** Called with the text for the breadcrumb and the browser tab. */
    setTitle(title: string): void;
}

/** The contents of the trace page, which shows the trace that the URL is for. */
export class TracePage {

    private readonly host: TracePageHost;
    private readonly display: TraceDisplay;
    private readonly exploreLink = document.createElement("a");

    private shownKey?: string;
    private isDisposed = false;

    public constructor(container: HTMLElement, host: TracePageHost) {
        this.host = host;

        this.exploreLink.textContent = "Grafana view";
        this.exploreLink.addEventListener("click", () => keepInGrafanaView(this.route?.traceId));

        this.display = new TraceDisplay(
            container,
            {
                data: host.data,
                runtime: host.runtime,
                actions: [this.exploreLink],
                isOnPage: () => this.route !== undefined,
            }
        );

        window.addEventListener("locationchange", this.window_locationchange);
        window.addEventListener("popstate", this.window_locationchange);

        void this.load();
    }

    public setTheme(theme: GrafanaTheme) {
        this.display.setTheme(theme);
    }

    public dispose() {
        this.isDisposed = true;

        window.removeEventListener("locationchange", this.window_locationchange);
        window.removeEventListener("popstate", this.window_locationchange);

        this.display.dispose();
    }

    private get route() {
        return readTraceRoute(new URL(location.href), this.host.runtime.config.appSubUrl);
    }

    private readonly window_locationchange = () => {
        queueMicrotask(() => {
            if (!this.isDisposed) {
                void this.load();
            }
        });
    };

    private async load() {
        const route = this.route;
        const { runtime } = this.host;

        // The key uses the default data source when the URL names none.
        // Span links always name one, so a link within the same trace would otherwise load the trace again.
        const dataSourceUid = route?.dataSourceUid ?? runtime.getDataSourceSrv().getList({ type: "tempo" })[0]?.uid;
        const key = route && `${dataSourceUid ?? ""}/${route.traceId}`;

        if (key === this.shownKey && key !== undefined) {
            return;
        }

        this.shownKey = key;
        this.exploreLink.hidden = route === undefined;

        if (route === undefined) {
            this.display.showMessage("Open a trace from Explore to see it here.");
            return;
        }

        this.host.setTitle(route.traceId);

        if (dataSourceUid !== undefined) {
            this.exploreLink.href = runtime.config.appSubUrl + buildExploreUrl(route.traceId, dataSourceUid);
        }

        const rootName = await this.display.load(route.traceId, dataSourceUid);

        if (rootName !== undefined && this.shownKey === key && !this.isDisposed) {
            this.host.setTitle(rootName);
        }
    }
}
