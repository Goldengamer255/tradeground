using Microsoft.AspNetCore.HttpOverrides;

namespace Tradeground.Api.Security;

/// <summary>
/// The security settings every response gets, in one place so Program.cs only calls AddSecurity and
/// UseSecurity: the real client address behind Azure's proxy, HTTPS-only (HSTS), the browser security
/// headers and a cap on request size.
/// </summary>
public static class SecurityHeaders
{
    /// <summary>
    /// The biggest request body accepted. Every request this app takes is a few hundred bytes of JSON;
    /// without a cap the server would read up to 30 MB (Kestrel's default) for each one, and a few
    /// scripts sending huge bodies at once could use up the container's half a gigabyte of memory.
    /// </summary>
    public const long MaxRequestBodyBytes = 1024 * 1024;

    /// <summary>
    /// Features this site never uses, switched off for it and for anything it could ever embed. If a
    /// script were somehow injected, it still couldn't ask for the camera, microphone or location.
    /// </summary>
    public const string PermissionsPolicy =
        "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()";

    /// <summary>
    /// Only this origin, ever. The site loads nothing from other origins (fonts are served from here),
    /// which blocks injected scripts, and no third party learns a player's IP address. 'wasm-unsafe-eval'
    /// is the one extra permission Blazor needs: it lets the browser compile the .NET runtime, which is
    /// WebAssembly, not script.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:; " +
        "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public static WebApplicationBuilder AddSecurity(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // In Azure, every request reaches the app through Container Apps' proxy, so the connection's
        // address is the proxy's and the connection itself is plain HTTP: every player would share one
        // rate limit and no request would look like HTTPS. The proxy adds the real address to
        // X-Forwarded-For and the original scheme ("https") to X-Forwarded-Proto. Only the last entry is
        // used (ForwardLimit 1): that is the one the proxy added; anything before it came from the client
        // and could be made up. Any proxy is trusted because the container can only be reached through
        // Azure's. (Run without a proxy, for example with docker compose on a laptop, a client could send
        // these headers itself; that only matters on the public internet, where Azure's proxy is always there.)
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        // HSTS tells the browser: "for the next year, only ever use HTTPS for this site", so nobody on the
        // same Wi-Fi can quietly downgrade a later visit to HTTP. Only sent over HTTPS (browsers ignore it
        // otherwise) and never for localhost, where developers use plain HTTP.
        builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));

        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = MaxRequestBodyBytes);
        return builder;
    }

    /// <summary>Adds the real client address, HSTS and the security headers to the request pipeline.</summary>
    public static WebApplication UseSecurity(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // First, so HSTS sees the request as the HTTPS it really was, and rate limits see the real address.
        app.UseForwardedHeaders();
        app.UseHsts();

        app.Use(async (context, next) =>
        {
            // Set just before the response starts, not now: the exception handler clears every header
            // before it writes a 500, and this way even that error page still gets them.
            context.Response.OnStarting(static state =>
            {
                var headers = ((HttpResponse)state).Headers;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Permissions-Policy"] = PermissionsPolicy;

                // Puts this site in its own browsing context group: a page that opened it in a popup can't
                // reach into its window, and it can't reach into theirs.
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                return Task.CompletedTask;
            }, context.Response);
            await next(context);
        });

        return app;
    }
}
