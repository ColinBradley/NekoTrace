/*
 * The parts of Grafana's plugin API that this plugin uses.
 * Grafana supplies the real modules at runtime. These types stand in for its npm packages, because there is no npm here.
 */

export interface DataSourceInstanceSettings {
    readonly uid: string;
    readonly name: string;
    readonly type: string;
}

export interface DataFrame {
    readonly length: number;
    readonly fields: readonly { readonly name: string; readonly values: readonly unknown[] }[];
}

export interface DataQueryResponse {
    readonly data: readonly DataFrame[];
    readonly error?: { readonly message?: string };
    readonly errors?: readonly { readonly message?: string }[];
}

export interface DataSourceApi extends DataSourceInstanceSettings {
    query(request: object): {
        subscribe(observer: {
            next(response: DataQueryResponse): void;
            error(error: unknown): void;
            complete(): void;
        }): { unsubscribe(): void };
    };
}

export interface GrafanaTheme {
    readonly isDark: boolean;
    readonly colors: {
        readonly background: { readonly canvas: string; readonly primary: string; readonly secondary: string };
        readonly border: { readonly weak: string; readonly medium: string; readonly strong: string };
        readonly text: { readonly primary: string; readonly secondary: string; readonly link: string };
        readonly success: { readonly text: string };
        readonly error: { readonly text: string };
    };
    readonly typography: { readonly fontFamilyMonospace: string };
}

/** What Grafana passes to an extension in the header of its trace view. */
export interface TraceViewHeaderContext {
    readonly traceID: string;
    readonly datasource?: DataSourceInstanceSettings;

    /** Grafana passes new copies of the spans at every render. */
    readonly spans: readonly GrafanaSpan[];
}

export interface KeyValue {
    readonly key: string;
    readonly value: unknown;
}

/** A reference from a span to its parent, or to a span that it links to. */
export interface SpanReference {
    /**
     * "CHILD_OF" for the span's parent, and "FOLLOWS_FROM" for a span link.
     * Undefined in a data frame, where every reference is a span link.
     */
    readonly refType?: string;

    readonly traceID: string;
    readonly spanID: string;

    /** The attributes of a span link. */
    readonly tags?: readonly KeyValue[] | null;
}

/** A span in Grafana's trace view. Its times are in microseconds. */
export interface GrafanaSpan {
    readonly spanID: string;
    readonly operationName: string;
    readonly kind?: string;

    /** Microseconds since the epoch. */
    readonly startTime: number;
    readonly duration: number;

    readonly statusCode?: number;
    readonly statusMessage?: string;
    readonly instrumentationLibraryName?: string;
    readonly instrumentationLibraryVersion?: string;
    readonly tags?: readonly KeyValue[];
    readonly process: { readonly tags: readonly KeyValue[] };

    /** Null in a data frame when the span has no links. */
    readonly references: readonly SpanReference[] | null;

    readonly logs?: readonly {
        readonly timestamp: number;
        readonly name?: string;
        readonly fields?: readonly KeyValue[] | null;
    }[];
}

export interface AppPlugin {
    setRootPage(component: () => unknown): AppPlugin;

    addComponent(config: {
        title: string;
        description: string;
        targets: string;
        component(props: TraceViewHeaderContext): unknown;
    }): AppPlugin;
}

export interface GrafanaData {
    readonly AppPlugin: new () => AppPlugin;
    readonly PageLayoutType: { readonly Custom: number };
    getDefaultTimeRange(): object;
}

export interface GrafanaRuntime {
    readonly PluginPage: unknown;
    readonly config: {
        readonly appSubUrl: string;
        readonly apps: Readonly<Record<string, { readonly version: string }>>;
    };
    readonly locationService: {
        getLocation(): { readonly pathname: string; readonly search: string; readonly hash: string };
        getHistory(): { listen(listener: () => void): () => void };
        push(location: string): void;
        replace(location: string): void;

        /** Changes some of the query parameters. A null value removes the parameter. */
        partial(query: Readonly<Record<string, string | null>>, replace?: boolean): void;
    };
    getDataSourceSrv(): {
        get(uid: string): Promise<DataSourceApi>;
        getList(filters: { type: string }): DataSourceInstanceSettings[];
    };
}

export interface GrafanaUi {
    readonly Button: unknown;
    readonly LinkButton: unknown;
    useTheme2(): GrafanaTheme;
}

export interface React {
    createElement(type: unknown, props: object | null, ...children: unknown[]): unknown;
    useEffect(effect: () => void | (() => void), dependencies: readonly unknown[]): void;
    useLayoutEffect(effect: () => void | (() => void), dependencies: readonly unknown[]): void;
    useRef<T>(initial: T | null): { current: T | null };
    useState<T>(initial: T): [T, (value: T) => void];
}
