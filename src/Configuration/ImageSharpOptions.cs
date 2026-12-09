using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp.Web.Middleware;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Imaging.ImageSharp;

namespace Webwonders.Baseline.ImageSharp.Configuration;

[ComposeAfter(typeof(ImageSharpComposer))]
public class ImageSharpOptions : IComposer
{
    public void Compose(IUmbracoBuilder builder)
        {
        builder.Services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, WebpAcceptMiddlewareStartupFilter>();
        builder.Services.AddOptions<WebpSettings>().Bind(builder.Config.GetSection(WebpSettings.ConfigurationName));
        builder.Services.AddOptions<ImageSharpMiddlewareOptions>().Configure<IOptions<WebpSettings>>((options, webpSettings) =>
        {
            // Capture existing task to not overwrite it
            var onParseCommandsAsync = options.OnParseCommandsAsync;
            options.OnParseCommandsAsync = async imageCommandContext =>
            {
                // Custom logic before

                await onParseCommandsAsync(imageCommandContext);

                // With an HMAC secret set (Umbraco 17+), ImageSharp.Web 400s unsigned requests that gain commands here.
                // Those are handled earlier by WebpAcceptMiddleware, which adds the commands together with a valid token.
                var canAddCommands = options.HMACSecretKey.Length == 0 || imageCommandContext.Commands.Count > 0;
                var isWebp = false;
                var excludeItem = false;

                var path = imageCommandContext.Context.Request.Path.ToString();
                isWebp = path.EndsWith("webp");

                var isMediaLibraryImage = path.StartsWith("/media/", StringComparison.OrdinalIgnoreCase);
                
                var noFormat = imageCommandContext.Context.Request.Query.ContainsKey("noformat")
                    || (imageCommandContext.Context.Request.Query.TryGetValue("format", out var fv) && fv == "noformat");

                if (canAddCommands && isMediaLibraryImage && !isWebp && imageCommandContext.Context.Request.GetTypedHeaders().Accept.Any(aValue => aValue.MediaType.Value == "image/webp"))
                {
                    if (!noFormat
                        && (path.EndsWith("png") || path.EndsWith("jpg") || path.EndsWith("jpeg")))
                    {
                        imageCommandContext.Commands.Remove("format");
                        imageCommandContext.Commands.Add("format", "webp");

                        if (imageCommandContext.Commands.Contains("quality") == false)
                        {
                            imageCommandContext.Commands.Add("quality", webpSettings.Value.WebpQuality.ToString(CultureInfo.InvariantCulture));
                        }

                        if (imageCommandContext.Context.Response.Headers.ContainsKey("Vary"))
                        {
                            imageCommandContext.Context.Response.Headers.Vary = "Accept";
                        }
                        else
                        {
                            imageCommandContext.Context.Response.Headers.Append("Vary", "Accept");
                        }

                    }
                }

                if (path.EndsWith("apng") || path.EndsWith("gif"))
                {
                    excludeItem = true;
                }


                bool doesntWantFormat = isWebp || noFormat || excludeItem;

                if (doesntWantFormat)
                {
                    imageCommandContext.Commands.Remove("format");
                }

                // ImageSharp.Web runs commands in order: a quality before the format is applied to the source encoder,
                // and the webp encoder then falls back to its default quality.
                if (imageCommandContext.Commands.TryGetValue("format", out var format)
                    && format == "webp"
                    && imageCommandContext.Commands.TryGetValue("quality", out var quality)
                    && imageCommandContext.Commands.IndexOf("quality") < imageCommandContext.Commands.IndexOf("format"))
                {
                    imageCommandContext.Commands.Remove("quality");
                    imageCommandContext.Commands.Add("quality", quality);
                }


                // Custom logic after
            };
        });
    }
}
