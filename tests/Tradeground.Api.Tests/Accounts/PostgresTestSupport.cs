using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Tradeground.Api.Accounts;
using Tradeground.Contracts;

namespace Tradeground.Api.Tests.Accounts;

/// <summary>
/// A test that needs a real PostgreSQL, which Testcontainers starts in Docker. On a computer without
/// Docker running it is skipped with a clear reason instead of failing. In CI (where GitHub sets CI=true)
/// it is never skipped: if Docker were missing there, the tests fail loudly rather than quietly not run.
/// </summary>
public sealed class DockerFactAttribute : FactAttribute
{
    public DockerFactAttribute()
    {
        if (!Docker.CanRunTests)
        {
            Skip = "Docker isn't running, so the PostgreSQL tests are skipped. Start Docker to run them (CI always does).";
        }
    }
}

public static class Docker
{
    private static readonly Lazy<bool> Running = new(() =>
    {
        try
        {
            using var docker = Process.Start(new ProcessStartInfo("docker", "info")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (docker is null)
            {
                return false;
            }

            _ = docker.StandardOutput.ReadToEndAsync(); // Drain the output so docker never blocks writing it.
            _ = docker.StandardError.ReadToEndAsync();
            if (!docker.WaitForExit(TimeSpan.FromSeconds(20)))
            {
                docker.Kill();
                return false;
            }

            return docker.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // The docker command isn't installed.
        }
    });

    public static bool IsCi => string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

    public static bool CanRunTests => IsCi || Running.Value;
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "PostgreSQL";
}

/// <summary>
/// One PostgreSQL container for all the account tests (starting one takes a few seconds). Each test then
/// gets its own empty database inside it, so tests can't see each other's players or leaderboards.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // The same major version as production (infra/main.bicep).
    private readonly PostgreSqlContainer? _container = Docker.CanRunTests
        ? new PostgreSqlBuilder("postgres:17-alpine").Build()
        : null;

    public async Task InitializeAsync()
    {
        if (_container is not null)
        {
            await _container.StartAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    /// <summary>Creates an empty database and starts the real app on it (which applies the migrations).</summary>
    public async Task<AccountsApp> StartAppAsync(int passwordAttemptsPerMinute = 10_000)
    {
        var container = _container ?? throw new InvalidOperationException("Docker isn't available.");
        var name = "test_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(container.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await create.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = name }.ConnectionString;
        var app = new AccountsApp(connectionString, passwordAttemptsPerMinute);
        _ = app.Server; // Start it now...

        // ...and wait for the migrations, which run in the background (see DatabaseMigration), because
        // some tests read and write the database directly instead of through the API.
        await app.Services.GetRequiredService<DatabaseMigration>().Completed;
        return app;
    }
}

/// <summary>The real app, with accounts switched on and pointed at one test database.</summary>
public sealed class AccountsApp(string connectionString, int passwordAttemptsPerMinute) : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Tradeground", connectionString);
        builder.UseSetting("Accounts:PasswordAttemptsPerMinute", passwordAttemptsPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// A browser: keeps cookies between requests. HTTPS, because the sign-in cookie is Secure and is
    /// never sent over plain HTTP.
    /// </summary>
    public HttpClient Browser(bool keepCookies = true) => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = keepCookies,
    });

    public static async Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string displayName, string password = "correct horse battery") =>
        await client.PostAsJsonAsync("/api/account/register", new RegisterRequest(email, password, displayName), Json);

    public static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password = "correct horse battery") =>
        await client.PostAsJsonAsync("/api/account/login", new LoginRequest(email, password), Json);
}
