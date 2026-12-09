using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp.Web;
using SixLabors.ImageSharp.Web.Commands;
using SixLabors.ImageSharp.Web.Middleware;

namespace Webwonders.Baseline.ImageSharp.Configuration;

/// <summary>
/// Converts plain media requests to webp for browsers that accept it.
/// ImageSharp.Web reads the request's HMAC token before <see cref="ImageSharpMiddlewareOptions.OnParseCommandsAsync"/>
/// runs and 400s any unsigned request that gains commands there, so with an HMAC secret configured the commands have to be
/// added to the query string up front, together with a token for them.
/// </summary>
public class WebpAcceptMiddlewareStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                RewriteQuery(context);
                await nextMiddleware();
            });

            next(app);
        };

    private static void RewriteQuery(HttpContext context)
    {
        var options = context.RequestServices.GetRequiredService<IOptions<ImageSharpMiddlewareOptions>>().Value;
        if (options.HMACSecretKey is not { Length: > 0 })
        {
            return;
        }

        var request = context.Request;
        var path = request.Path.ToString();
        if (!path.StartsWith("/media/", StringComparison.OrdinalIgnoreCase)
            || !(path.EndsWith("png") || path.EndsWith("jpg") || path.EndsWith("jpeg"))
            || request.Query.ContainsKey("noformat")
            || request.Query.ContainsKey(HMACUtilities.TokenCommand)
            || !request.GetTypedHeaders().Accept.Any(a => a.MediaType.Value == "image/webp"))
        {
            return;
        }

        // Only requests without any real commands are ours to sign; anything else must carry its own token.
        var authorization = context.RequestServices.GetRequiredService<RequestAuthorizationUtilities>();
        var commands = context.RequestServices.GetRequiredService<IRequestParser>().ParseRequestCommands(context);
        authorization.StripUnknownCommands(commands);
        if (commands.Count > 0)
        {
            return;
        }

        var quality = context.RequestServices.GetRequiredService<IOptions<WebpSettings>>().Value.WebpQuality
            .ToString(CultureInfo.InvariantCulture);

        var query = QueryString.Create(new[]
        {
            new KeyValuePair<string, string?>("format", "webp"),
            new KeyValuePair<string, string?>("quality", quality),
        });

        var token = authorization.ComputeHMAC(request.Host, request.PathBase + request.Path, query, CommandHandling.Sanitize);
        request.QueryString = request.QueryString.Add(HMACUtilities.TokenCommand, token ?? string.Empty)
            .Add("format", "webp").Add("quality", quality);

        context.Response.Headers.Append("Vary", "Accept");
    }
}
