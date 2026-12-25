using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Tradeground.Web.Services;

namespace Tradeground.Web.Tests.Support;

/// <summary>
/// Renders a component to HTML with Blazor's own HtmlRenderer (no extra test library), with a fake
/// address bar, a JavaScript runtime that only records calls, and an account service whose server
/// answers "accounts are off" unless told otherwise.
/// </summary>
internal sealed partial class StaticRender : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly HtmlRenderer _renderer;

    public StaticRender(string path = "", string accountStatus = """{"enabled":false,"user":null}""")
    {
        Navigation = new TestNavigation(path);
        var http = new HttpClient(new StatusHandler(accountStatus)) { BaseAddress = new Uri(TestNavigation.Base) };
        _services = new ServiceCollection()
            .AddSingleton<NavigationManager>(Navigation)
            .AddSingleton<IJSRuntime>(Js)
            .AddSingleton(new AccountSession(new AccountApi(http)))
            .BuildServiceProvider();
        _renderer = new HtmlRenderer(_services, NullLoggerFactory.Instance);
    }

    public TestNavigation Navigation { get; }

    public RecordingJs Js { get; } = new();

    public Dispatcher Dispatcher => _renderer.Dispatcher;

    public Task<string> Render<TComponent>(params (string Name, object? Value)[] parameters)
        where TComponent : IComponent => Render(typeof(TComponent), parameters);

    public Task<string> Render(Type component, params (string Name, object? Value)[] parameters) =>
        _renderer.Dispatcher.InvokeAsync(async () =>
        {
            var view = ParameterView.FromDictionary(parameters.ToDictionary(p => p.Name, p => p.Value));
            var output = await _renderer.RenderComponentAsync(component, view);
            await output.QuiescenceTask;
            return output.ToHtmlString();
        });

    /// <summary>Renders one component on its own, in a throwaway renderer.</summary>
    public static async Task<string> Html<TComponent>(params (string Name, object? Value)[] parameters)
        where TComponent : IComponent
    {
        await using var render = new StaticRender();
        return await render.Render<TComponent>(parameters);
    }

    public async ValueTask DisposeAsync()
    {
        await _renderer.DisposeAsync();
        await _services.DisposeAsync();
    }

    /// <summary>Every opening tag of one element type ("a", "svg") in rendered HTML.</summary>
    public static IReadOnlyList<string> Tags(string html, string element) =>
        Regex.Matches(html, $@"<{element}\b[^>]*>", RegexOptions.IgnoreCase).Select(match => match.Value).ToList();

    /// <summary>The value of one attribute in an opening tag, or null when the tag doesn't have it.</summary>
    public static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, $@"\s{Regex.Escape(name)}=""([^""]*)""");
        if (match.Success)
        {
            return WebUtility.HtmlDecode(match.Groups[1].Value);
        }

        // An empty value (href="") is written as a bare attribute.
        return Regex.IsMatch(tag, $@"\s{Regex.Escape(name)}(?=[\s/>])") ? "" : null;
    }

    /// <summary>The space-separated classes of a tag.</summary>
    public static string[] Classes(string tag) =>
        (Attribute(tag, "class") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Every href in rendered HTML, decoded.</summary>
    public static IReadOnlyList<string> Hrefs(string html) =>
        Tags(html, "a").Select(tag => Attribute(tag, "href")).OfType<string>().ToList();

    /// <summary>The address bar: starts at a path and records where the app sends the player.</summary>
    internal sealed class TestNavigation : NavigationManager
    {
        public const string Base = "https://tradeground.test/";

        public TestNavigation(string path) => Initialize(Base, Base + path);

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            Uri = ToAbsoluteUri(uri).ToString();
            NotifyLocationChanged(isInterceptedLink: false);
        }
    }

    /// <summary>Remembers every JavaScript call and answers with the default value.</summary>
    internal sealed class RecordingJs : IJSRuntime
    {
        private readonly List<(string Identifier, object?[] Args)> _calls = [];

        public IReadOnlyList<(string Identifier, object?[] Args)> Calls
        {
            get
            {
                lock (_calls)
                {
                    return _calls.ToList();
                }
            }
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            lock (_calls)
            {
                _calls.Add((identifier, args ?? []));
            }

            return ValueTask.FromResult(default(TValue)!);
        }
    }

    /// <summary>The server, as far as the account menu can tell: answers the status call with fixed JSON.</summary>
    private sealed class StatusHandler(string statusJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri?.AbsolutePath == "/api/account/status"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(statusJson, System.Text.Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
