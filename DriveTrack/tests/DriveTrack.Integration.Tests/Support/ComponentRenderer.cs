using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace DriveTrack.Integration.Tests.Support;

// Built on the framework's HtmlRenderer: bunit cannot be restored here (no nuget.org access).
internal static class ComponentRenderer
{
    public static Task<string> RenderAsync<TComponent>(
        IDictionary<string, object?>? parameters = null,
        Action<IServiceCollection>? configureServices = null,
        CultureInfo? culture = null)
        where TComponent : IComponent =>
        RenderAsync<TComponent>(parameters, configureServices, waitForQuiescence: true, culture);

    // The only way to see a loading state. Quiescence is not awaited: the stub service never completes.
    public static Task<string> RenderFirstPassAsync<TComponent>(
        IDictionary<string, object?>? parameters = null,
        Action<IServiceCollection>? configureServices = null,
        CultureInfo? culture = null)
        where TComponent : IComponent =>
        RenderAsync<TComponent>(parameters, configureServices, waitForQuiescence: false, culture);

    public static Task<string> RenderThenAsync<TComponent>(
        Action<IServiceCollection> configureServices,
        Func<IServiceProvider, Task> act,
        CultureInfo? culture = null,
        IDictionary<string, object?>? parameters = null)
        where TComponent : IComponent =>
        RenderAsync<TComponent>(
            parameters,
            configureServices,
            waitForQuiescence: true,
            culture,
            act);

    private static async Task<string> RenderAsync<TComponent>(
        IDictionary<string, object?>? parameters,
        Action<IServiceCollection>? configureServices,
        bool waitForQuiescence,
        CultureInfo? culture = null,
        Func<IServiceProvider, Task>? act = null)
        where TComponent : IComponent
    {
        var requested = culture ?? CultureInfo.GetCultureInfo("uk-UA");
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;

        CultureInfo.CurrentCulture = requested;
        CultureInfo.CurrentUICulture = requested;

        try
        {
            await using var services = BuildServices(configureServices);
            var loggerFactory = services.GetRequiredService<ILoggerFactory>();

            await using var renderer = new HtmlRenderer(services, loggerFactory);

            var view = ParameterView.FromDictionary(
                parameters ?? new Dictionary<string, object?>());

            // The renderer is single-threaded; calling in from the test thread throws.
            return await renderer.Dispatcher.InvokeAsync(async () =>
            {
                if (!waitForQuiescence)
                {
                    return renderer.BeginRenderingComponent<TComponent>(view).ToHtmlString();
                }

                var output = await renderer.RenderComponentAsync<TComponent>(view);

                if (act is not null)
                {
                    await act(services);
                }

                return output.ToHtmlString();
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static ServiceProvider BuildServices(Action<IServiceCollection>? configureServices)
    {
        var services = new ServiceCollection();

        services.AddLogging();

        // No ResourcesPath, matching Program.cs.
        services.AddLocalization();

        services.AddSingleton<IJSRuntime, UncallableJSRuntime>();

        services.AddSingleton(TimeProvider.System);

        // The default encoder escapes Cyrillic to numeric references; widened so assertions read as text.
        services.AddSingleton(HtmlEncoder.Create(UnicodeRanges.All));

        services.AddSingleton<NavigationManager>(new RecordingNavigationManager());

        // Last, so a test can replace anything above.
        configureServices?.Invoke(services);

        return services.BuildServiceProvider();
    }

    // Static rendering must never reach JS, so a call here throws rather than returning a default.
    private sealed class UncallableJSRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            throw new InvalidOperationException(
                $"A statically rendered component called JavaScript ('{identifier}'). Interop "
                    + "belongs in OnAfterRenderAsync or later, which static rendering never runs.");

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier,
            CancellationToken cancellationToken,
            object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    internal sealed class RecordingNavigationManager : NavigationManager
    {
        public RecordingNavigationManager(string? path = null) =>
            Initialize("http://localhost/", "http://localhost/" + (path ?? string.Empty).TrimStart('/'));

        public List<string> Visited { get; } = [];

        protected override void NavigateToCore(string uri, NavigationOptions options) => Visited.Add(uri);
    }
}
