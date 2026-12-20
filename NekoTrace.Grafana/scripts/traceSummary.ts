import { formatAttributeValue, formatDuration, formatTime } from "../../NekoTrace.Web/scripts/trace-view/localValueFormatting.ts";
import { StatusCode, type SpanData } from "../../NekoTrace.Web/scripts/trace-view/types.ts";

/** Fills a description list with the facts about a whole trace. The list is empty when there are no spans. */
export function showTraceSummary(list: HTMLDListElement, spans: readonly SpanData[]): void {
    list.replaceChildren();

    if (spans.length === 0) {
        return;
    }

    let startTimeMs = Infinity;
    let endTimeMs = -Infinity;
    let errorCount = 0;
    const services = new Set<string>();

    for (const span of spans) {
        startTimeMs = Math.min(startTimeMs, span.startTimeMs);
        endTimeMs = Math.max(endTimeMs, span.endTimeMs);

        if (span.statusCode === StatusCode.Error) {
            errorCount++;
        }

        const service = span.attributes["service.name"];

        if (service) {
            services.add(String(service));
        }
    }

    addItem(list, "Start", formatTime(new Date(startTimeMs).toISOString()));
    addItem(list, "Duration", formatDuration(endTimeMs - startTimeMs));
    addItem(list, "Spans", formatAttributeValue(spans.length));

    if (errorCount > 0) {
        addItem(list, "Errors", formatAttributeValue(errorCount)).className = "nekotrace-errors";
    }

    if (services.size > 0) {
        const names = [...services].join(", ");
        const item = addItem(list, "Services", names);

        item.className = "nekotrace-services";
        item.title = names;
    }
}

function addItem(list: HTMLDListElement, label: string, value: string): HTMLElement {
    const item = document.createElement("div");
    const term = document.createElement("dt");
    const description = document.createElement("dd");

    term.textContent = label;
    description.textContent = value;

    item.append(term, description);
    list.append(item);

    return item;
}
