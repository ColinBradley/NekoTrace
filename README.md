# NekoTrace

[Collects](https://opentelemetry.io/docs/collector/) and displays [Open Telemetry](https://opentelemetry.io/) data.

- Delightful [tracing](https://opentelemetry.io/docs/concepts/signals/traces/) flame graph-esk viewer with multiple span layout options.
- Filtering and ordering of traces and spans in tables.
- View by trace or span type.
- Simple to run - [portable executable](https://github.com/ColinBradley/NekoTrace/releases/latest) with no infrastructure dependencies (like a database).
- All stored in memory (with retention option(s)).
- Built in MCP server at `http://localhost:8347/mcp`, there's also a cli for better analysis (advertised by the MCP).

Available on [Docker Hub](https://hub.docker.com/r/colinbradley/nekotrace).

- Safe releases: `docker run -p 4317:4317 -p 4318:4318 -p 8347:8347 -d --pull=always colinbradley/nekotrace:latest`
- Brave releases: `docker run -p 4317:4317 -p 4318:4318 -p 8347:8347 --rm --pull=always colinbradley/nekotrace:dev`

### In Grafana

NekoTrace's trace viewer is also available inside Grafana, for traces stored in Tempo. [This image](https://hub.docker.com/r/colinbradley/nekotrace-grafana-lgtm) is [grafana/otel-lgtm](https://github.com/grafana/docker-otel-lgtm) with the viewer added: `docker run -p 3000:3000 -p 4317:4317 -p 4318:4318 --rm --pull=always colinbradley/nekotrace-grafana-lgtm:latest` The image has a `dev` tag too.

The viewer replaces Grafana's own trace view in Explore, Traces Drilldown and dashboards. "Grafana view" switches back for one trace, and "Use NekoTrace by default" turns the replacement off. "Full page" opens the trace on a page of its own, with a URL to share.

## Demo

Check out a demo [here](https://www.youtube.com/watch?v=FP72uz0fI4Y).

![The trace list beside a checkout trace, with a failed card charge selected](Content/Screenshot-2026-12-21.png)

## Notes

This is a work in progress, but very usable (well, I think so - despite it being a little ugly).

Neko means cat in Japanese, cats are small and cute. They are not dogs with lots of data. A lot of good names were taken.

## Trace Viewer Tips

- Click and drag to pan.
- `MouseWheel` to zoom in and out.
- `Alt + MouseWheel` to scroll vertically.
- `Alt + Shift + MouseWheel` to scroll horizontally.
- `Shift` + click and drag to zoom to a time range. `Escape` or releasing `Shift` cancels.
- Double click to reset zoom and location.
- Click or drag on the minimap to move the view. `Shift` + drag and double click also work on the minimap.
