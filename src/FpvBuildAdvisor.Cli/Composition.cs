using FpvBuildAdvisor.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FpvBuildAdvisor.Cli;

/// <summary>Reads configuration (appsettings.json, user secrets, environment) and registers the Core services; the registration itself lives in Core.</summary>
public static class Composition
{
    public static IServiceProvider Build(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
        builder.Logging.SetMinimumLevel(LogLevel.Information);

        // appsettings.json ships next to the executable, not in the current directory; user secrets must load
        // regardless of environment (the default host only adds them in Development).
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true)
            .AddUserSecrets<Program>(optional: true)
            .AddEnvironmentVariables()
            .AddCommandLine(args.Where(a => a.StartsWith("--Data") || a.StartsWith("--Gcp") || a.StartsWith("--Qdrant") || a.StartsWith("--Claude")).ToArray());

        builder.Services.AddFpvBuildAdvisor(builder.Configuration);

        return builder.Build().Services;
    }
}
