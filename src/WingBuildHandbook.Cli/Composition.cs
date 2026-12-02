using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Infrastructure;

namespace WingBuildHandbook.Cli;

/// <summary>Reads configuration (appsettings.json, user secrets, environment) and registers the Core services; the registration itself lives in Core.</summary>
public static class Composition
{
    public static IServiceProvider Build(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        // chat --debug also shows each Claude round and tool call.
        if (args.Contains("--debug")) builder.Logging.AddFilter("WingBuildHandbook", LogLevel.Debug);

        // appsettings.json ships next to the executable, not in the current directory; user secrets must load
        // regardless of environment (the default host only adds them in Development).
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true)
            .AddUserSecrets<Program>(optional: true)
            .AddEnvironmentVariables()
            .AddCommandLine(args.Where(a => a.StartsWith("--Data") || a.StartsWith("--Gcp") || a.StartsWith("--Qdrant") || a.StartsWith("--Claude")).ToArray());

        builder.Services.AddWingBuildHandbook(builder.Configuration);

        return builder.Build().Services;
    }
}
