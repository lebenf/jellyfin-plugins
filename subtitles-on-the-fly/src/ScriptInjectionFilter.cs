using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Jellyfin.Plugin.SubtitlesOnTheFly;

/// <summary>
/// Adds the client scripts to the web client's index page while it is served.
/// Nothing on disk is modified, so removing the plugin removes every trace of it.
/// </summary>
public class ScriptInjectionFilter : IStartupFilter
{
    private static readonly string _version = typeof(ScriptInjectionFilter).Assembly.GetName().Version!.ToString();

    // Relative to /web/, so it also works when the server has a base URL.
    private static readonly string _tags =
        $"<script defer src=\"../SubtitlesOnTheFly/Web/core.js?v={_version}\"></script>"
        + $"<script defer src=\"../SubtitlesOnTheFly/Web/client.js?v={_version}\"></script>";

    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(InvokeAsync);
        next(app);
    };

    /// <summary>Inserts the script tags before the end of the document head.</summary>
    /// <param name="html">The original page.</param>
    /// <returns>The page with the scripts, or the original if it has no head.</returns>
    internal static string Inject(string html)
    {
        var index = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return index < 0 ? html : html.Insert(index, _tags);
    }

    private static bool IsIndexPage(HttpRequest request)
        => HttpMethods.IsGet(request.Method)
            && request.Path.Value is { } path
            && (path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase));

    private static async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (!IsIndexPage(context.Request))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // We need the full, uncompressed page: a 304 would revive a copy cached without the scripts.
        var requestHeaders = context.Request.Headers;
        requestHeaders.Remove(HeaderNames.AcceptEncoding);
        requestHeaders.Remove(HeaderNames.IfNoneMatch);
        requestHeaders.Remove(HeaderNames.IfModifiedSince);
        requestHeaders.Remove(HeaderNames.Range);

        var response = context.Response;
        var originalBody = response.Body;
        using var buffer = new MemoryStream();
        response.Body = buffer;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            response.Body = originalBody;
        }

        var bytes = buffer.ToArray();
        if (response.StatusCode == StatusCodes.Status200OK
            && response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
        {
            bytes = Encoding.UTF8.GetBytes(Inject(Encoding.UTF8.GetString(bytes)));
            response.Headers.Remove(HeaderNames.ETag);
            response.Headers.Remove(HeaderNames.LastModified);
            response.Headers.CacheControl = "no-cache";
            response.ContentLength = bytes.Length;
        }

        if (bytes.Length > 0)
        {
            await originalBody.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
        }
    }
}
