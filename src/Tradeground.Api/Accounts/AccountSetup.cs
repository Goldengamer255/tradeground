using System.Threading.RateLimiting;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Tradeground.Api.Data;
using Tradeground.Api.Records;

namespace Tradeground.Api.Accounts;

/// <summary>Whether accounts are switched on. Registered either way, so any code can ask.</summary>
public sealed record AccountsFeature(bool Enabled);

/// <summary>
/// Everything optional accounts need, in one place, so Program.cs only calls AddAccounts and
/// UseAccountsAsync. Accounts are switched on by one setting: the connection string
/// ConnectionStrings:Tradeground. Without it nothing here is registered and the app runs for guests
/// exactly as before.
/// </summary>
public static class AccountSetup
{
    public const string ConnectionStringName = "Tradeground";

    /// <summary>The rate-limit policy on sign-up, sign-in and account deletion.</summary>
    public const string PasswordAttemptsPolicy = "password-attempts";

    /// <summary>
    /// What a managed identity asks Microsoft Entra ID for to sign in to Azure Database for PostgreSQL.
    /// The token it gets back is used as the password: it is short-lived and nothing is stored anywhere.
    /// </summary>
    private const string PostgresTokenScope = "https://ossrdbms-aad.database.windows.net/.default";

    public static WebApplicationBuilder AddAccounts(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var config = builder.Configuration;
        var connectionString = config.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // No database: accounts are off. NoGameRecords (registered in Program.cs) stays in place.
            services.AddSingleton(new AccountsFeature(false));
            return builder;
        }

        services.AddSingleton(new AccountsFeature(true));

        // ---- The database ----
        // One NpgsqlDataSource for the whole app: it owns the connection pool. Registered with a
        // factory so the container disposes it (closing the pool) when the app stops.
        var useManagedIdentity = config.GetValue<bool>("Database:UseManagedIdentity");
        var managedIdentityClientId = config["AZURE_CLIENT_ID"];
        services.AddSingleton(_ => BuildDataSource(connectionString, useManagedIdentity, managedIdentityClientId));

        // A factory, not just AddDbContext: EfGameRecords is a singleton and opens its own short-lived
        // contexts. AddDbContextFactory also registers AppDbContext per request for Identity to use.
        services.AddDbContextFactory<AppDbContext>((sp, options) => Configure(options, sp.GetRequiredService<NpgsqlDataSource>()));

        // Saving games: replaces the do-nothing NoGameRecords.
        services.Replace(ServiceDescriptor.Singleton<IGameRecords, EfGameRecords>());

        // ---- Identity: users, password hashing, lockout ----
        services
            .AddIdentityCore<AppUser>(options =>
            {
                // Length over complexity, as NIST SP 800-63B recommends: a long passphrase is stronger and
                // easier to remember than "P@ssw0rd!", and forced symbols just lead to predictable patterns.
                options.Password.RequiredLength = AccountEndpoints.MinPasswordLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;

                // Five wrong passwords in a row pause the account for 15 minutes, so nobody can guess a
                // password by trying thousands. (The rate limit below also slows guessing per address.)
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;

                // The email is the sign-in name and must be unique. Identity also needs a UserName; it is
                // set to the email, so any character an email may contain is allowed in it.
                options.User.RequireUniqueEmail = true;
                options.User.AllowedUserNameCharacters = "";

                // There is no email sending yet, so emails can't be confirmed. Said honestly in the README.
                options.SignIn.RequireConfirmedEmail = false;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddUserValidator<DisplayNameValidator>();

        // ---- Sign-in cookie ----
        // A cookie, not a token kept by JavaScript: the browser app and the API share one origin, and an
        // HttpOnly cookie can't be read by any script, so an injected script couldn't steal it.
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(options =>
        {
            // "__Host-" makes the browser itself insist on Secure, Path=/ and no Domain, so the cookie
            // can only ever come from this exact site over HTTPS.
            options.Cookie.Name = "__Host-tradeground";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;

            // Strict: the browser never sends the cookie on a request started by another site. That is
            // the defence against cross-site request forgery: a malicious page can't act as the player.
            options.Cookie.SameSite = SameSiteMode.Strict;

            // Signed in for 14 days, renewed while the player keeps visiting.
            options.ExpireTimeSpan = TimeSpan.FromDays(14);
            options.SlidingExpiration = true;

            // This is an API: answer 401 or 403 instead of redirecting to a login page that doesn't exist.
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
        services.AddAuthorization();

        // The keys that encrypt the cookie live in the database (see AppDbContext.DataProtectionKeys).
        services.AddDataProtection().SetApplicationName("Tradeground").PersistKeysToDbContext<AppDbContext>();

        // ---- Rate limit on password attempts ----
        // Per IP address, a fixed number of sign-ups, sign-ins and deletions a minute. Lockout protects
        // one account; this slows one attacker trying many accounts. Configurable so tests can use a low limit.
        var attemptsPerMinute = config.GetValue("Accounts:PasswordAttemptsPerMinute", 10);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                await Results.Problem(
                        title: "Too many tries",
                        detail: "Too many attempts from this connection. Wait a minute and try again.",
                        statusCode: StatusCodes.Status429TooManyRequests)
                    .ExecuteAsync(context.HttpContext);
            };
            options.AddPolicy(PasswordAttemptsPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = attemptsPerMinute, Window = TimeSpan.FromMinutes(1) }));
        });

        // In Azure, every request reaches the app through Container Apps' proxy, so the connection's
        // address is the proxy's: every player would share one rate limit. The proxy adds the real
        // address to X-Forwarded-For. Only the last entry is used (ForwardLimit 1): that is the one the
        // proxy added; anything before it came from the client and could be made up. Any proxy is
        // trusted because the container can only be reached through Azure's.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            options.ForwardLimit = 1;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        return builder;
    }

    /// <summary>
    /// Brings the database schema up to date, then adds sign-in to the request pipeline. Does nothing
    /// when accounts are off.
    /// </summary>
    public static async Task UseAccountsAsync(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<AccountsFeature>().Enabled)
        {
            return;
        }

        // Migrations run at startup, before the first request. Simple, and safe here because at most one
        // copy of the app runs (maxReplicas: 1 in infra/main.bicep). With several copies starting at once
        // they could race to change the schema; then migrations would become a separate deploy step
        // (dotnet ef migrations bundle) that runs once before the new version starts.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();
        }

        app.UseForwardedHeaders();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
    }

    /// <summary>The EF Core settings, shared by the app and the design-time factory so both see one model.</summary>
    public static DbContextOptionsBuilder<AppDbContext> Configure(DbContextOptionsBuilder<AppDbContext> options, string connectionString) =>
        options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();

    private static void Configure(DbContextOptionsBuilder options, NpgsqlDataSource dataSource) =>
        options
            // Retries a command a few times if the connection drops for a moment (a brief network
            // blip in the cloud), instead of failing the request.
            .UseNpgsql(dataSource, npgsql => npgsql.EnableRetryOnFailure())
            // Tables and columns in snake_case (chart_calls.moment_now), PostgreSQL's own style, so
            // hand-written SQL needs no "QuotedNames".
            .UseSnakeCaseNamingConvention();

    private static NpgsqlDataSource BuildDataSource(string connectionString, bool useManagedIdentity, string? clientId)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);

        // Npgsql first offers Kerberos (GSS) encryption, which needs a system library the slim "chiseled"
        // container doesn't have: it would log an error on every new connection before falling back to
        // ordinary TLS. Nothing here uses Kerberos, so skip that step.
        builder.ConnectionStringBuilder.GssEncryptionMode = GssEncryptionMode.Disable;

        if (useManagedIdentity)
        {
            if (string.IsNullOrWhiteSpace(clientId))
            {
                throw new InvalidOperationException(
                    "Database:UseManagedIdentity is true but AZURE_CLIENT_ID is not set: it names the managed identity to sign in as.");
            }

            // No password anywhere. Azure gives the app's managed identity an Entra ID token on request
            // (from inside Azure only), and PostgreSQL accepts that token as the password. Tokens expire,
            // so a fresh one is fetched every few minutes for new connections; Azure.Identity caches the
            // token, so most of these calls don't even leave the machine. On failure, retry soon.
            var credential = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId));
            builder.UsePeriodicPasswordProvider(
                async (_, cancellationToken) =>
                    (await credential.GetTokenAsync(new TokenRequestContext([PostgresTokenScope]), cancellationToken)).Token,
                successRefreshInterval: TimeSpan.FromMinutes(5),
                failureRefreshInterval: TimeSpan.FromSeconds(10));
        }

        return builder.Build();
    }
}
