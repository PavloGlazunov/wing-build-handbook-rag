using Anthropic;
using FpvBuildAdvisor.Core.Agent;
using FpvBuildAdvisor.Core.Usage;
using FpvBuildAdvisor.Infrastructure;
using FpvBuildAdvisor.Infrastructure.Claude;
using FpvBuildAdvisor.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddFpvBuildAdvisor(builder.Configuration);
// One conversation per browser circuit: a scope lives as long as the circuit, and so does its AdvisorTools.
builder.Services.AddScoped(sp => new ChatSession(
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
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
