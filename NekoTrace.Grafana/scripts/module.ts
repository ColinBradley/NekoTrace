/*
 * The plugin's entry point.
 * Grafana loads module.js as an AMD module, so this file can't have an import or export statement.
 * Either statement would make module.js an ES module, which Grafana can't load.
 * This file uses import types for its types, and import() to load the rest of the plugin.
 */

declare function define(dependencies: string[], factory: (...modules: never[]) => object): void;

define(
    ["@grafana/data", "@grafana/runtime", "@grafana/ui", "react"],
    (
        data: import("./grafana.ts").GrafanaData,
        runtime: import("./grafana.ts").GrafanaRuntime,
        ui: import("./grafana.ts").GrafanaUi,
        react: import("./grafana.ts").React
    ) => {
        type TraceViewHeaderContext = import("./grafana.ts").TraceViewHeaderContext;
        type TracePage = import("./tracePage.ts").TracePage;
        type InlineTrace = import("./inlineTrace.ts").InlineTrace;

        const PLUGIN_ID = "nekotrace-app";
        const TRACE_VIEW_HEADER = "grafana/traceview/header/actions";

        // Matches the element that holds a panel's contents, in Explore, Traces Drilldown and dashboards.
        const PANEL_CONTENT_SELECTOR = "[data-testid='data-testid panel content']";

        // styles.css hides Grafana's view in an element with this attribute.
        const REPLACED_ATTRIBUTE = "data-nekotrace-replaced";

        const { appSubUrl, apps } = runtime.config;

        // The version is in the path because Grafana lets the browser cache plugin files.
        const assetsUrl = `${appSubUrl}/public/plugins/${PLUGIN_ID}/${apps[PLUGIN_ID]!.version}`;
        const scriptsUrl = `${assetsUrl}/NekoTrace.Grafana/scripts`;

        const importPage = (): Promise<typeof import("./tracePage.ts")> => import(`${scriptsUrl}/tracePage.js`);
        const importHeaderActions = (): Promise<typeof import("./headerActions.ts")> => import(`${scriptsUrl}/headerActions.js`);

        const stylesheet = document.createElement("link");
        stylesheet.rel = "stylesheet";
        stylesheet.href = `${assetsUrl}/styles.css`;
        document.head.append(stylesheet);

        // Undefined until the module has loaded.
        // Grafana loads this plugin before it shows a page, so the module is normally ready when a trace is first drawn.
        let headerActions: typeof import("./headerActions.ts") | undefined;

        const loadHeaderActions = importHeaderActions().then(module => {
            module.markPage();

            return headerActions = module;
        });

        function canOpen(trace: TraceViewHeaderContext | undefined) {
            return trace?.datasource?.type === "tempo";
        }

        function TraceRootPage() {
            const containerRef = react.useRef<HTMLElement>(null);
            const [page, setPage] = react.useState<TracePage | undefined>(undefined);
            const [title, setTitle] = react.useState("Trace");
            const theme = ui.useTheme2();

            react.useEffect(() => {
                let isUnmounted = false;
                let created: TracePage | undefined;

                void importPage().then(({ TracePage }) => {
                    if (!isUnmounted) {
                        created = new TracePage(containerRef.current!, { data, runtime, setTitle });
                        setPage(created);
                    }
                });

                return () => {
                    isUnmounted = true;
                    created?.dispose();
                };
            }, []);

            react.useEffect(() => page?.setTheme(theme), [page, theme]);

            return react.createElement(
                runtime.PluginPage,
                { layout: data.PageLayoutType.Custom, pageNav: { text: title } },
                react.createElement("div", { ref: containerRef, className: "nekotrace-page" })
            );
        }

        /**
         * The controls in the header of Grafana's trace view that switch to NekoTrace.
         * The component also swaps Grafana's view for NekoTrace's, inside the panel that holds it.
         * It is a component and not a plugin link, because Grafana draws plugin links as buttons without a URL.
         */
        function NekoTraceActions(trace: TraceViewHeaderContext) {
            const { traceID, datasource } = trace;
            const dataSourceUid = datasource?.uid;

            const anchorRef = react.useRef<HTMLElement>(null);
            const [ready, setReady] = react.useState(headerActions);
            const [choice, setChoice] = react.useState<{ traceID: string; isInline: boolean } | undefined>(undefined);
            const inlineTraceRef = react.useRef<InlineTrace>(null);
            const theme = ui.useTheme2();

            const isInline = ready !== undefined && canOpen(trace) && (
                choice?.traceID === traceID ? choice.isInline : ready.shouldOpenInNekoTrace(traceID)
            );

            react.useEffect(() => void loadHeaderActions.then(module => setReady(module)), []);

            // A layout effect runs before the browser paints, so Grafana's view isn't seen first.
            react.useLayoutEffect(() => {
                const panel = anchorRef.current?.closest<HTMLElement>(PANEL_CONTENT_SELECTOR);

                if (!isInline || !panel) {
                    return;
                }

                // This attribute must be set before InlineTrace is created,
                // because InlineTrace measures the panel without Grafana's view in it.
                panel.setAttribute(REPLACED_ATTRIBUTE, "");

                const inlineTrace = new ready.InlineTrace(
                    panel,
                    {
                        data,
                        runtime,
                        traceId: traceID,
                        dataSourceUid: dataSourceUid!,
                        showGrafanaView: () => setChoice({ traceID, isInline: false }),
                    }
                );

                inlineTrace.setTheme(theme);
                inlineTraceRef.current = inlineTrace;

                return () => {
                    inlineTraceRef.current = null;
                    panel.removeAttribute(REPLACED_ATTRIBUTE);
                    inlineTrace.dispose();
                };
            }, [isInline, traceID, dataSourceUid]);

            // The effect depends on the number of spans and not on the spans themselves.
            // Grafana passes new span objects at every render, so the viewer would otherwise reload every time.
            react.useLayoutEffect(
                () => inlineTraceRef.current?.show(trace.spans),
                [isInline, traceID, dataSourceUid, trace.spans?.length]
            );

            react.useEffect(() => inlineTraceRef.current?.setTheme(theme), [theme]);

            if (ready === undefined) {
                return null;
            }

            if (!canOpen(trace)) {
                // styles.css hides Grafana's view until an element with this class is in its header.
                return react.createElement("div", { className: "nekotrace-actions" });
            }

            const openPage = () => {
                ready.keepInGrafanaView(undefined);
                ready.keepTrace(dataSourceUid!, traceID, ready.readGrafanaSpans(trace.spans));
            };

            return react.createElement(
                "div",
                { ref: anchorRef, className: "nekotrace-actions" },
                react.createElement(
                    ui.Button,
                    {
                        size: "sm",
                        variant: "primary",
                        fill: "outline",
                        tooltip: "Show this trace in NekoTrace's trace viewer, in place of this view",
                        onClick: () => {
                            ready.keepInGrafanaView(undefined);
                            setChoice({ traceID, isInline: true });
                        },
                    },
                    "NekoTrace view"
                ),
                react.createElement(
                    ui.LinkButton,
                    {
                        href: appSubUrl + ready.buildTraceUrl(traceID, dataSourceUid!),
                        size: "sm",
                        variant: "primary",
                        fill: "outline",
                        tooltip: "Open this trace on NekoTrace's own page",
                        onClick: openPage,
                    },
                    "Open in NekoTrace"
                )
            );
        }

        const plugin = new data.AppPlugin()
            .setRootPage(TraceRootPage)
            .addComponent({
                title: "Open in NekoTrace",
                description: "Shows the trace in NekoTrace's trace viewer",
                targets: TRACE_VIEW_HEADER,
                component: NekoTraceActions,
            });

        return { plugin };
    }
);
