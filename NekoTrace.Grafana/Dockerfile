# grafana/otel-lgtm with NekoTrace's trace viewer added.
# Build it from the root of the repository: docker build -f NekoTrace.Grafana/Dockerfile .

# The otel-lgtm release to build on. Updating it is a manual step.
# https://hub.docker.com/r/grafana/otel-lgtm/tags
# publish.yml reads the version from the ARG line, to put it in the release tag.
ARG LGTM_VERSION=0.44.0

FROM mcr.microsoft.com/dotnet/sdk:11.0.100-resolute-amd64 AS build
ARG SOURCE_REVISION
WORKDIR /src
COPY ["Directory.Packages.props", "Directory.Build.props", ".editorconfig", "./"]
COPY ["NekoTrace.Grafana/NekoTrace.Grafana.csproj", "NekoTrace.Grafana/"]
RUN dotnet restore "NekoTrace.Grafana/NekoTrace.Grafana.csproj"
COPY ["NekoTrace.Web/tsconfig.json", "NekoTrace.Web/"]
COPY ["NekoTrace.Web/scripts/trace-view/", "NekoTrace.Web/scripts/trace-view/"]
COPY ["NekoTrace.Grafana/", "NekoTrace.Grafana/"]
RUN dotnet build "NekoTrace.Grafana/NekoTrace.Grafana.csproj" -c Release --no-restore -p:SourceRevisionId=$SOURCE_REVISION

FROM grafana/otel-lgtm:${LGTM_VERSION} AS final
# The plugin goes in the folder for the plugins that Grafana ships with.
# In /data/grafana/plugins, a volume mounted at /data would hide the plugin.
COPY --from=build /src/NekoTrace.Grafana/dist/ /otel-lgtm/grafana/data/plugins-bundled/nekotrace-app/
COPY NekoTrace.Grafana/provisioning/ /otel-lgtm/grafana/conf/provisioning/plugins/
ENV GF_PLUGINS_ALLOW_LOADING_UNSIGNED_PLUGINS=nekotrace-app
