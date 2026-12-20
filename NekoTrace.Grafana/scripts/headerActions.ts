/** What module.ts needs for its controls in the header of Grafana's trace view, as one module to import. */
export { keepInGrafanaView, markPage, shouldOpenInNekoTrace } from "./defaultView.ts";
export { InlineTrace } from "./inlineTrace.ts";
export { keepTrace } from "./latestTrace.ts";
export { buildTraceUrl } from "./routes.ts";
export { readGrafanaSpans } from "./tempoTrace.ts";
