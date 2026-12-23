using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using WingBuildHandbook.Core;

namespace WingBuildHandbook.Infrastructure;

/// <summary>
/// Exports traces, metrics and logs over OTLP, but only when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (environment variable or
/// configuration): without a collector the exporter would only log connection errors. The spans come from <see cref="Telemetry"/>; the
/// HTTP client instrumentation adds the calls to Ollama, Vertex, the reranker and Qdrant under them.
/// Locally the endpoint is the Aspire dashboard of <c>.\podman\aspire.ps1</c>: <c>$env:OTEL_EXPORTER_OTLP_ENDPOINT = "http://localhost:4317"</c>.
/// </summary>
public static class TelemetryServiceCollectionExtensions
{
    public const string EndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public static bool IsTelemetryEnabled(IConfiguration config) => !string.IsNullOrWhiteSpace(config[EndpointKey]);

    public static IServiceCollection AddWingBuildHandbookTelemetry(this IServiceCollection services, IConfiguration config, string serviceName)
    {
        if (!IsTelemetryEnabled(config)) return services;

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing => tracing.AddSource(Telemetry.SourceName).AddHttpClientInstrumentation())
            .WithMetrics(metrics => metrics.AddMeter(Telemetry.SourceName).AddHttpClientInstrumentation().AddRuntimeInstrumentation())
            .WithLogging()
            .UseOtlpExporter();
        return services;
    }

    /// <summary>
    /// For a host that never starts (the CLI builds a service provider and runs a command): the providers are created on first use, so
    /// without this nothing listens to the spans. Disposing the provider at the end of the run flushes what is still queued.
    /// </summary>
    public static IServiceProvider StartWingBuildHandbookTelemetry(this IServiceProvider services)
    {
        services.GetService<TracerProvider>();
        services.GetService<MeterProvider>();
        return services;
    }
}
