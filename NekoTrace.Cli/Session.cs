namespace NekoTrace.Cli;

using System.CommandLine;
using System.Net.Http.Headers;
using System.Net.Http.Json;

/// <summary>
/// The connection to the server for one run of a subcommand.
/// The session also holds the output format and the trace that <c>--file</c> uploaded, if any.
/// </summary>
internal sealed class Session : IDisposable
{
    private readonly HttpClient mHttp;

    private Session(HttpClient http, string format)
    {
        mHttp = http;
        this.Format = format;
    }

    public string Format { get; }

    /// <summary>
    /// The id of the first trace that <c>--file</c> uploaded, or null when there was no <c>--file</c>.
    /// </summary>
    public string? UploadedTraceId { get; private set; }

    public static async Task<Session> OpenAsync(ParseResult parseResult, CancellationToken cancellationToken)
    {
        var address = parseResult.GetValue(GlobalOptions.Server) ?? GlobalOptions.DEFAULT_SERVER;

        if (!Uri.TryCreate(address, UriKind.Absolute, out var server) || !server.Scheme.StartsWith("http", StringComparison.Ordinal))
        {
            throw new CliException(
                "--server: '" + address + "' is not an http address. It wants a whole one, like "
                + GlobalOptions.DEFAULT_SERVER + "."
            );
        }

        var http = new HttpClient()
        {
            BaseAddress = new Uri(server.GetLeftPart(UriPartial.Authority) + "/"),

            // Long enough to upload a very large trace, but still finite, so a stalled server is reported in the end.
            Timeout = TimeSpan.FromMinutes(10),
        };

        var session = new Session(http, parseResult.GetValue(GlobalOptions.Format) ?? "text");

        if (parseResult.GetValue(GlobalOptions.File) is { } file)
        {
            session.UploadedTraceId = await session.UploadAsync(file, cancellationToken);
        }

        return session;
    }

    /// <summary>
    /// Returns the trace id to work on.
    /// That is <paramref name="given"/> when it is not empty, and otherwise <see cref="UploadedTraceId"/>.
    /// Throws a <see cref="CliException"/> when neither is set.
    /// </summary>
    public string RequireTraceId(string? given)
    {
        if (given is { Length: > 0 })
        {
            return given;
        }

        return this.UploadedTraceId
            ?? throw new CliException(
                "No trace id. Give one, or --file a saved trace to work on. `NekoTrace.Cli traces` lists what "
                + "the server is holding."
            );
    }

    /// <summary>
    /// Fetches one endpoint and copies the response body to standard output as it arrives.
    /// Returns <see cref="ExitCodes.OK"/> on success.
    /// When the server refuses the request, writes its reason to standard error and returns
    /// <see cref="ExitCodes.REFUSED"/>.
    /// </summary>
    /// <remarks>
    /// The body is streamed rather than read into a string, because a large trace in flat format is very long,
    /// and whatever reads the pipe can start on the first line.
    /// The bytes are copied unchanged, so a pipe receives exactly what the server sent.
    /// </remarks>
    public async Task<int> WriteAsync(string path, Query query, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path + this.WithFormat(query));
        using var response = await this.SendAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return await RefusedAsync(
                await response.Content.ReadAsStringAsync(cancellationToken),
                response.ReasonPhrase
            );
        }

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = Console.OpenStandardOutput();

        await body.CopyToAsync(output, cancellationToken);

        return ExitCodes.OK;
    }

    public void Dispose()
    {
        mHttp.Dispose();
    }

    private Query WithFormat(Query query) =>
        query.Add("format", this.Format);

    private async Task<string?> UploadAsync(FileInfo file, CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();

        await using var contents = file.OpenRead();
        using var filePart = new StreamContent(contents);

        filePart.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        // "spans" is the field name that the UI's import form uses.
        // The endpoint reads every file on the form under any field name.
        // The file name must be sent, because the endpoint decides from it whether to decompress the file.
        form.Add(filePart, "spans", file.Name);

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/trace-files") { Content = form };

        // Asking for JSON makes the endpoint answer with the ids of the uploaded traces.
        // Without this header, the endpoint answers 204 with no body, as the browser's import form needs.
        // See TraceFilesController.
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await this.SendAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var reason = await response.Content.ReadAsStringAsync(cancellationToken);

            throw new CliException(
                "--file: " + file.Name + " was not accepted. "
                + (string.IsNullOrWhiteSpace(reason) ? response.ReasonPhrase : reason.Trim())
            );
        }

        var ids = await response.Content.ReadFromJsonAsync<string[]>(cancellationToken);

        if (ids is not { Length: > 0 })
        {
            throw new CliException(
                "--file: " + file.Name + " held no trace. A trace file is the JSON the UI's download button "
                + "or NekoTrace's own trace directory writes, gzipped or not."
            );
        }

        // The upload note goes to standard error,
        // because standard output carries only the command's answer and may be parsed.
        await Console.Error.WriteLineAsync(
            "# uploaded " + file.Name + " — trace " + string.Join(", ", ids),
            cancellationToken
        );

        return ids[0];
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await mHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (HttpRequestException failure)
        {
            throw new CliException(
                "Nothing answered at " + mHttp.BaseAddress + " (" + failure.Message + "). NekoTrace has to "
                + "be running for this to have anything to ask: start it, or point --server at where it is.",
                ExitCodes.UNREACHABLE
            );
        }
        catch (TaskCanceledException failure) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CliException(
                "Timed out waiting for " + mHttp.BaseAddress + " (" + failure.Message + ").",
                ExitCodes.UNREACHABLE
            );
        }
    }

    private static async Task<int> RefusedAsync(string body, string? reasonPhrase)
    {
        await Console.Error.WriteLineAsync(string.IsNullOrWhiteSpace(body) ? reasonPhrase : body.TrimEnd());

        return ExitCodes.REFUSED;
    }
}
