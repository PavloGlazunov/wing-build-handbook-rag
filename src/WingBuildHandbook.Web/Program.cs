using Anthropic;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Infrastructure;
using WingBuildHandbook.Infrastructure.Claude;
using WingBuildHandbook.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddWingBuildHandbook(builder.Configuration);
builder.Services.AddWingBuildHandbookTelemetry(builder.Configuration, "WingBuildHandbook.Web");
// One conversation per browser circuit: a scope lives as long as the circuit, and so does its AdvisorTools.
builder.Services.AddScoped(sp => ClaudeAdvisor.CreateSession(
    sp.GetRequiredService<AdvisorTools>(),
    sp.GetRequiredService<ClaudeOptions>(),
    (request, onText, ct) => ClaudeStreaming.SendAsync(sp.GetRequiredService<Lazy<AnthropicClient>>().Value, request, onText, ct),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger<AdvisorAgent>(),
    sp.GetRequiredService<UploadedDatasheetReader>()));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();

// The pinout verification page (/review) writes to the catalog files, so it is a development tool: neither the page nor its image
// endpoint exists outside the Development environment.
if (app.Environment.IsDevelopment())
{
    app.MapGet("/review/{componentId}/page", (string componentId, string source, int page, PinoutReviewer reviewer) =>
        reviewer.RenderPage(componentId, source, page) is { } png ? Results.File(png, "image/png") : Results.NotFound());
}

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
