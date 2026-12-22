using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
}
