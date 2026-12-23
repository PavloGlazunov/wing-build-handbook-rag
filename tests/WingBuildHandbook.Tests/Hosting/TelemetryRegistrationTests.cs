using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using WingBuildHandbook.Infrastructure;

namespace WingBuildHandbook.Tests.Hosting;

public class TelemetryRegistrationTests
{
    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWingBuildHandbookTelemetry(config, "test");
        return services.BuildServiceProvider();
    }

    [Fact]
    public void AddWingBuildHandbookTelemetry_NoEndpoint_RegistersNothing()
    {
        // Arrange
        using var provider = Build([]);

        // Act
        provider.StartWingBuildHandbookTelemetry();

        // Assert
        provider.GetService<TracerProvider>().Should().BeNull();
    }

    [Fact]
    public void AddWingBuildHandbookTelemetry_WithEndpoint_StartsTracerProvider()
    {
        // Arrange
        using var provider = Build(new() { [TelemetryServiceCollectionExtensions.EndpointKey] = "http://localhost:4317" });

        // Act
        provider.StartWingBuildHandbookTelemetry();

        // Assert
        provider.GetService<TracerProvider>().Should().NotBeNull();
    }

    [Fact]
    public void AddWingBuildHandbookTelemetry_WithEndpoint_ExporterListensToTheAppMeter()
    {
        // Arrange
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(WingBuildHandbook.Core.Telemetry).TypeHandle);
        using var provider = Build(new() { [TelemetryServiceCollectionExtensions.EndpointKey] = "http://localhost:4317" });
        List<System.Diagnostics.Metrics.Instrument> instruments = [];
        using var probe = new System.Diagnostics.Metrics.MeterListener();
        probe.InstrumentPublished = (instrument, _) =>
        {
            if (instrument.Meter.Name == WingBuildHandbook.Core.Telemetry.SourceName) instruments.Add(instrument);
        };

        // Act
        provider.StartWingBuildHandbookTelemetry();
        probe.Start(); // replays every existing instrument; the probe itself enables none, so Enabled comes from the exporter

        // Assert
        instruments.Select(i => i.Name).Should().Contain(["gen_ai.client.token.usage", "gen_ai.client.operation.duration"]);
        instruments.Should().OnlyContain(i => i.Enabled);
    }
}
