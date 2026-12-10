using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SvgEditor.Web.Features.Canvas.CanvasPage;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Shared.Mediator;
using SvgEditor.Web.Shared.Storage;
using SvgEditor.Web.Shared.Validation;

namespace SvgEditor.Web;

/// <summary>Production Web composition, independent of starting the WebAssembly runtime.</summary>
public static class WebServiceRegistration
{
    public static IServiceCollection AddSvgEditorServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Application owns the editing slices. Scan its assembly, not the Blazor host.
        var assembly = typeof(EditorState).Assembly;
        services.AddMediator(assembly);
        services.AddValidators(assembly);

        services.AddSingleton<EditorState>();
        services.AddSingleton(provider => provider.GetRequiredService<EditorState>().History);
        services.AddSingleton<IStorageService, BrowserStorageService>();
        services.AddSingleton<AutoSaveService>();

        services.AddSingleton<EditorContextBuilder>();
        services.AddScoped<CopilotCommandApplier>();
        services.AddHttpClient<CopilotApiClient>(client =>
        {
            client.BaseAddress = new Uri(configuration["services:svgeditor-api:https:0"]
                ?? configuration["services:svgeditor-api:http:0"]
                ?? "https://localhost:7079");
        }).RedactLoggedHeaders(_ => true);

        return services;
    }
}
