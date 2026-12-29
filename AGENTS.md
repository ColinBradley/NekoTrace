## Commands

Requires the .NET 11 SDK.

```powershell
dotnet build NekoTrace.slnx
```

```powershell
dotnet run --project NekoTrace.Web/NekoTrace.Web.csproj
```

Running serves the UI on <http://localhost:8347> and listens for OTLP on 4317 (gRPC) / 4318 (HTTP).

```powershell
dotnet run --project NekoTrace.Cli/NekoTrace.Cli.csproj -- --help
```

The CLI needs the web app already running, since all it does is call it. `NekoTrace.Cli <command> --file TestTraces/whatever.json.gz` uploads a saved trace and queries it in one go, which is the quickest way to exercise the read API against real data.

```powershell
dotnet test NekoTrace.slnx
```

Verification is `dotnet build` (warnings are meaningful, see below) plus `dotnet test`. The tests cover little of the Blazor UI and none of the gRPC services. After a change to either, also run the app and send telemetry to it.

`TestTraces/` is gitignored, so it is often absent — but when sample traces exist locally, that is where they are: downloaded `.json.gz` trace files, useful for exercising the upload path (`POST /api/trace-files`) against real data rather than synthesised spans. Files saved by older builds can carry base64 ids instead of hex, which makes them worth keeping around.

TypeScript under `NekoTrace.Web/scripts/` is compiled as part of `dotnet build` into `NekoTrace.Web/wwwroot/js/`; never edit the generated JS there. There is no npm and no bundler — `Microsoft.TypeScript.MSBuild` runs `tsc` over `NekoTrace.Web/tsconfig.json`.

A TypeScript change never needs the app restarted. In Development, `MapStaticAssets` serves `wwwroot/` from disk with `Cache-Control: no-cache`, so recompile and reload the page. Recompile with the `tsc` binary the package carries in the NuGet cache, under `microsoft.typescript.msbuild/<version>/tools/runtimes/<rid>/`, run with `-p NekoTrace.Web/tsconfig.json`.

## Architecture

Three .NET projects: `NekoTrace.Web`, `NekoTrace.Cli` and `NekoTrace.Tests` covering both. A fourth, `NekoTrace.Grafana`, holds no .NET code. The app itself is an in-memory OpenTelemetry collector plus a Blazor Server UI for browsing what it collected. No database, no external dependencies.

`NekoTrace.Cli` builds `NekoTrace.Cli`, a thin HTTP client over the web app's read API — it references nothing of `NekoTrace.Web` and analyses nothing itself, so a change to the analysis engine reaches it without being touched.

`NekoTrace.Grafana` is a Grafana app plugin that shows Tempo traces in the trace viewer. Its Dockerfile builds an image of `grafana/otel-lgtm` with the plugin added. The plugin compiles its own copy of `NekoTrace.Web/scripts/trace-view/`, so a change to the viewer reaches both hosts and needs checking in both.

To try the plugin, build `NekoTrace.Grafana/NekoTrace.Grafana.csproj`, then run this command from the root of the repository. Replace `LGTM_VERSION` with the version in `NekoTrace.Grafana/Dockerfile`. Stop `NekoTrace.Web` first, because it listens on ports 4317 and 4318 too.

```powershell
docker run --name nekotrace-grafana --rm -d -p 3000:3000 -p 4317:4317 -p 4318:4318 -e GF_DEFAULT_APP_MODE=development -e GF_PLUGINS_ALLOW_LOADING_UNSIGNED_PLUGINS=nekotrace-app -v "${PWD}/NekoTrace.Grafana/dist:/otel-lgtm/grafana/data/plugins-bundled/nekotrace-app" -v "${PWD}/NekoTrace.Grafana/provisioning:/otel-lgtm/grafana/conf/provisioning/plugins" grafana/otel-lgtm:LGTM_VERSION
```

Grafana is then on <http://localhost:3000>, and traces sent to 4317 (gRPC) or 4318 (HTTP) are stored in the container's Tempo.

After each build, run `docker restart nekotrace-grafana` and reload the page. The build deletes and recreates `dist`, and a running container can't see the new folder. Development mode stops the browser from reusing cached scripts, whose URLs only change with the version or commit.

The `docker run` command also works in a cloud development container that has Docker installed. If the Docker daemon isn't running in the cloud container, start it with `dockerd > /tmp/dockerd.log 2>&1 &`.

**Two web hosts, one process.** `Program.cs` builds *two* independent `WebApplication`s on separate `Task`s:

- the **collector app** — gRPC services (`GrpcServices/`) on port 4317 and the OTLP/HTTP endpoints of `Endpoints/OtlpHttpEndpoints.cs` (`/v1/traces`, `/v1/metrics`) on 4318, accepting both protobuf and JSON bodies;
- the **web app** — Blazor Server UI + `Controllers/` on port 8347. `WebAppFactory.cs` registers its services and maps its endpoints.

`TracesRepository` and `MetricsRepository` are shared between both.

Logs and profiles gRPC services exist so exporters don't error, but they discard everything. Only traces and metrics are stored (for now).

Three rules cut across everything:

- **Repositories mutate under a lock and publish immutable snapshots.** Readers never lock. Produce a new immutable collection rather than mutating in place.
- **UI state lives in the URL.** Pages use `[SupplyParameterFromQuery]` and navigate with `replace: true`, so views stay shareable. Keep new view options query-parameter-driven. The trace viewer holds to the same rule from TypeScript, writing the query string itself and telling its host it changed.
- **The UI renders for the viewer's browser, never the host.** Timestamps are stored as UTC and converted on the way out by the scoped `BrowserTimeZone` service; numbers and dates are formatted by `CurrentCulture`, which `UseRequestLocalization` sets from `Accept-Language`. Values coming *back* from form controls are always invariant, so parse them through `Utilities/InputValues.cs` (or `BrowserTimeZone.ParseInputToLocal`) rather than directly. The trace viewer reaches the same end from the client, formatting through `Intl` against the browser's own locale and zone. Nothing may read the host's zone or locale: NekoTrace usually runs in a UTC, invariant-culture container.

## Conventions

`.editorconfig` is large and enforced (`Directory.Build.props` sets `EnforceCodeStyleInBuild`, `AnalysisMode=All` and `TreatWarningsAsErrors` for every project). The non-obvious ones:

- private/internal fields are `mCamelCase`, statics are `sCamelCase`, consts are `ALL_UPPER`;
- `this.` is required for properties, methods and events, but *not* for fields (hence `mFoo` bare, `this.Bar` qualified);
- file-scoped namespaces, `using` directives *inside* the namespace, System directives not sorted first;
- open brace on a new line; 4 spaces.

The build doesn't enforce these four, so check them yourself:

- name things so that they make sense where they are used, without a comment: `sNotSentSpanDataProperties`, not `sNotSent`;
- never use primary constructors, and give records `required` `init` properties rather than constructor parameters, even small private ones;
- in a component, methods go after `OnInitialized`, below the fields and properties;
- handle null for every OTLP sub-message you read, such as `Resource`, `Scope`, `Status` or an attribute's `Value`. An exporter can leave any of them unset, and the compiler won't warn because the generated protobuf code has no nullable annotations.

When an analyzer rule genuinely doesn't apply, suppress it narrowly with `#pragma warning disable CAxxxx` plus the rule name in the comment, matching existing usage. To turn a rule down everywhere, set its severity in `.editorconfig` (which the IDE reads live) rather than adding to `NoWarn`. `WarningsNotAsErrors` in `Directory.Build.props` is the escape hatch if an SDK upgrade lands a new warning mid-flight — don't relax `TreatWarningsAsErrors` itself.

Blazor components use the `.razor` + `.razor.cs` partial-class split with scoped `.razor.css`; put logic in the code-behind.

Markdown: put each paragraph, list item and table row on one line, however long it runs. Don't hard wrap it at a column.

Adhere to machine line ending choices. Windows line endings are probably CRLF. It'll all get stored as LF anyway.

## Comments and docs

Follow [docs/writing.md](docs/writing.md) whenever you write or change a comment, a doc comment or Markdown. Read it before you start, and finish every piece of work with the writing pass it describes, ideally run by a sub-agent that starts without your context.

In short: say what the reader needs to use the code or change it safely, and nothing else. Leave out what the code already says, how a decision was reached, and measurements that go stale.
