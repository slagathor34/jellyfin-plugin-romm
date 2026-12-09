using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Jellyfin.Plugin.RomM.Web;

/// <summary>
/// Puts <see cref="IndexHtmlInjectionMiddleware"/> at the front of Jellyfin's pipeline,
/// outside response compression, so it sees index.html as plain text.
/// </summary>
public sealed class ClientScriptStartupFilter : IStartupFilter
{
    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.UseMiddleware<IndexHtmlInjectionMiddleware>();
            next(app);
        };
    }
}
