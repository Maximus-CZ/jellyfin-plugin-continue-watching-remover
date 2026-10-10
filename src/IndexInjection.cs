using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Jellyfin.Plugin.ContinueWatchingRemover;

/// <summary>
/// Puts <see cref="IndexInjectionMiddleware"/> in front of the whole server pipeline.
/// </summary>
public class IndexInjectionStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.UseMiddleware<IndexInjectionMiddleware>();
            next(app);
        };
    }
}

/// <summary>
/// Adds a script tag for the client script to jellyfin-web's index.html as it is served.
/// The file on disk is never modified.
/// </summary>
public class IndexInjectionMiddleware
{
    private const string Marker = "ContinueWatchingRemover/ClientScript";

    private static readonly string ScriptTag =
        "<script defer=\"defer\" src=\"../" + Marker + "?v="
        + typeof(Plugin).Assembly.GetName().Version + "\"></script>";

    private readonly RequestDelegate _next;
    private readonly ILogger<IndexInjectionMiddleware> _logger;

    public IndexInjectionMiddleware(RequestDelegate next, ILogger<IndexInjectionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsIndexRequest(context.Request))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        // Get a plain, full 200 response that we can edit.
        context.Request.Headers.Remove(HeaderNames.AcceptEncoding);
        context.Request.Headers.Remove(HeaderNames.IfNoneMatch);
        context.Request.Headers.Remove(HeaderNames.IfModifiedSince);

        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        var response = context.Response;
        var isHtml = response.ContentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) ?? false;
        var isEncoded = !string.IsNullOrEmpty(response.Headers.ContentEncoding.ToString());

        if (response.StatusCode == StatusCodes.Status200OK && isHtml && !isEncoded)
        {
            var html = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            var bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (bodyEnd >= 0 && !html.Contains(Marker, StringComparison.Ordinal))
            {
                var bytes = Encoding.UTF8.GetBytes(html.Insert(bodyEnd, ScriptTag));
                response.ContentLength = bytes.Length;
                response.Headers.Remove(HeaderNames.ETag);
                response.Headers.CacheControl = "no-cache";
                await originalBody.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            if (bodyEnd < 0)
            {
                _logger.LogWarning("[ContinueWatchingRemover] index.html has no </body>, script not injected");
            }
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(originalBody, context.RequestAborted).ConfigureAwait(false);
    }

    private static bool IsIndexRequest(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method))
        {
            return false;
        }

        var path = (request.PathBase + request.Path).Value ?? string.Empty;
        return path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase);
    }
}
