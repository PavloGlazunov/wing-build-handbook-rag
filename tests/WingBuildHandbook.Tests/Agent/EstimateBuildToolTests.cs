using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Agent;

public class EstimateBuildToolTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fpv-estimate").FullName;
    private readonly AdvisorTools _tools;

    public EstimateBuildToolTests()
    {
        File.WriteAllText(Path.Combine(_dir, "wing.json"), """
            {"id":"wing","name":"Wing","type":"Airframe","weightGrams":500,"wingspanMm":860,"wingAreaDm2":23,
             "liftCoefficientCl":1.0,"maxTakeoffWeightG":1100,"missionPreset":"LongRange"}
            """);
        File.WriteAllText(Path.Combine(_dir, "pack.json"), """
            {"id":"pack","name":"Pack","type":"Battery","weightGrams":500,"cellsMin":4,"cellsMax":4,
             "capacityMah":8000,"chemistry":"LiIon","nominalCellV":3.6}
            """);
        File.WriteAllText(Path.Combine(_dir, "rx.json"), """
            {"id":"rx","name":"RX","type":"Receiver","weightGrams":2,"frequencyBand":"Band2_4GHz","powerInput":"Bec5V"}
            """);
        _tools = new AdvisorTools(CatalogStore.Load(_dir), new FakeDocStore(), new FakeEmbeddingGenerator());
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Json(double? value) => value is { } v ? v.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null";

    private async Task<JsonElement> Estimate(double? cruiseKmh, double? windKmh, double? controlTxPowerMw) =>
        JsonDocument.Parse(await _tools.DispatchAsync("estimate_build", JsonDocument.Parse(
            $$"""
            {"parts":[{"id":"wing","qty":1},{"id":"pack","qty":1},{"id":"rx","qty":1}],"payloadG":null,"missionPreset":null,
             "cruiseSpeedKmh":{{Json(cruiseKmh)}},"windKmh":{{Json(windKmh)}},"controlTxPowerMw":{{Json(controlTxPowerMw)}}}
            """).RootElement, CancellationToken.None)).RootElement;

    [Fact]
    public async Task DispatchAsync_WindAndTransmitterPower_ReachEstimator()
    {
        // Arrange
        const double cruiseKmh = 54;

        // Act
        var calm = await Estimate(cruiseKmh, null, null);
        var windy = await Estimate(cruiseKmh, 20, 1000);

        // Assert
        calm.GetProperty("windKmh").GetDouble().Should().Be(0);
        windy.GetProperty("windKmh").GetDouble().Should().Be(20);
        windy.GetProperty("radiusKm").GetDouble().Should().BeLessThan(calm.GetProperty("radiusKm").GetDouble());
        windy.GetProperty("controlRangeKm").GetDouble().Should().BeApproximately(27.6, 0.1); // 1000 mW, typical -105 dBm
        calm.GetProperty("controlRangeKm").GetDouble().Should().BeApproximately(13.8, 0.1);  // default 250 mW
    }

    [Fact]
    public async Task DispatchAsync_DefaultWindAndPower_ReportsPowerModelAndLimitingFactorByName()
    {
        // Arrange
        const double cruiseKmh = 54;

        // Act
        var result = await Estimate(cruiseKmh, null, null);

        // Assert
        result.GetProperty("powerModel").GetString().Should().Be("Polar");
        result.GetProperty("limitingFactor").GetString().Should().Be("ControlLink"); // 13.8 km link < battery radius
        result.GetProperty("liftToDrag").GetDouble().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task DispatchAsync_NegativeWind_ReturnsToolErrorInsteadOfThrowing()
    {
        // Arrange
        const double windKmh = -5;

        // Act
        var result = await Estimate(54, windKmh, null);

        // Assert
        result.GetProperty("error").GetString().Should().Contain("estimate_build").And.Contain("windKmh");
    }

    [Fact]
    public void ToolSchemas_EstimateBuildSchema_DeclaresNewArgumentsAsNullableNumbers()
    {
        // Arrange
        var schema = JsonDocument.Parse(ToolSchemas.All.Single(t => t.Name == "estimate_build").InputSchemaJson).RootElement;

        // Act
        var properties = schema.GetProperty("properties");

        // Assert
        properties.TryGetProperty("windKmh", out _).Should().BeTrue();
        properties.TryGetProperty("controlTxPowerMw", out _).Should().BeTrue();
        properties.GetProperty("windKmh").GetProperty("anyOf").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task DispatchAsync_TemperatureAndAltitude_ReachEstimator()
    {
        // Arrange
        const string parts = """[{"id":"wing","qty":1},{"id":"pack","qty":1}]""";
        async Task<JsonElement> At(double temperatureC, double altitudeM) =>
            JsonDocument.Parse(await _tools.DispatchAsync("estimate_build", JsonDocument.Parse(
                $$"""
                {"parts":{{parts}},"payloadG":null,"missionPreset":null,"cruiseSpeedKmh":null,"windKmh":null,"controlTxPowerMw":null,
                 "temperatureC":{{Json(temperatureC)}},"altitudeM":{{Json(altitudeM)}}}
                """).RootElement, CancellationToken.None)).RootElement;

        // Act
        var standard = await At(15, 0);
        var hotAndHigh = await At(30, 1500);

        // Assert
        standard.GetProperty("airDensityKgM3").GetDouble().Should().Be(1.225);
        hotAndHigh.GetProperty("airDensityKgM3").GetDouble().Should().BeLessThan(1.0);
        hotAndHigh.GetProperty("stallSpeedKmh").GetDouble().Should().BeGreaterThan(standard.GetProperty("stallSpeedKmh").GetDouble());
        hotAndHigh.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()).Should().Contain(a => a!.Contains("Air density"));
    }

    [Fact]
    public async Task DispatchAsync_AltitudeWithoutTemperature_UsesStandardTemperatureAtThatAltitude()
    {
        // Arrange
        var arguments = JsonDocument.Parse(
            """
            {"parts":[{"id":"wing","qty":1},{"id":"pack","qty":1}],"payloadG":null,"missionPreset":null,"cruiseSpeedKmh":null,
             "windKmh":null,"controlTxPowerMw":null,"temperatureC":15,"altitudeM":2000}
            """).RootElement;

        // Act
        var result = JsonDocument.Parse(await _tools.DispatchAsync("estimate_build", arguments, CancellationToken.None)).RootElement;

        // Assert
        result.GetProperty("airDensityKgM3").GetDouble().Should().BeApproximately(1.007, 0.002);
    }

    [Fact]
    public void ToolSchemas_EstimateBuildTemperatureAndAltitude_ArePlainNumbersWithoutUnionTypedParameter()
    {
        // Arrange
        var schema = JsonDocument.Parse(ToolSchemas.All.Single(t => t.Name == "estimate_build").InputSchemaJson).RootElement;

        // Act
        var properties = schema.GetProperty("properties");

        // Assert
        properties.GetProperty("temperatureC").GetProperty("type").GetString().Should().Be("number");
        properties.GetProperty("altitudeM").GetProperty("type").GetString().Should().Be("number");
    }

    [Fact]
    public void ToolSchemas_AllToolsTogether_StayWithinUnionTypedParameterLimit()
    {
        // Arrange
        // Strict tools share the structured-output compiler limit: more than 16 union-typed parameters is a 400.
        var tools = ToolSchemas.All;

        // Act
        var unions = tools.Sum(t => CountAnyOf(JsonDocument.Parse(t.InputSchemaJson).RootElement));

        // Assert
        unions.Should().BeLessThanOrEqualTo(16);
    }

    private static int CountAnyOf(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Sum(p => (p.NameEquals("anyOf") ? 1 : 0) + CountAnyOf(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Sum(CountAnyOf),
        _ => 0,
    };
}
