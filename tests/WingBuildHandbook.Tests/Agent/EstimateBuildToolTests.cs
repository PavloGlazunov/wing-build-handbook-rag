using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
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
    public async Task Wind_and_transmitter_power_reach_the_estimator()
    {
        var calm = await Estimate(54, null, null);
        var windy = await Estimate(54, 20, 1000);

        calm.GetProperty("windKmh").GetDouble().Should().Be(0);
        windy.GetProperty("windKmh").GetDouble().Should().Be(20);
        windy.GetProperty("radiusKm").GetDouble().Should().BeLessThan(calm.GetProperty("radiusKm").GetDouble());
        windy.GetProperty("controlRangeKm").GetDouble().Should().BeApproximately(27.6, 0.1); // 1000 mW, typical -105 dBm
        calm.GetProperty("controlRangeKm").GetDouble().Should().BeApproximately(13.8, 0.1);  // default 250 mW
    }

    [Fact]
    public async Task Result_reports_the_power_model_and_the_limiting_factor_by_name()
    {
        var result = await Estimate(54, null, null);

        result.GetProperty("powerModel").GetString().Should().Be("Polar");
        result.GetProperty("limitingFactor").GetString().Should().Be("ControlLink"); // 13.8 km link < battery radius
        result.GetProperty("liftToDrag").GetDouble().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Invalid_wind_is_reported_as_a_tool_error_instead_of_throwing()
    {
        var result = await Estimate(54, -5, null);

        result.GetProperty("error").GetString().Should().Contain("estimate_build").And.Contain("windKmh");
    }

    [Fact]
    public void Estimate_schema_declares_the_new_arguments_as_nullable_numbers()
    {
        var schema = JsonDocument.Parse(ToolSchemas.All.Single(t => t.Name == "estimate_build").InputSchemaJson).RootElement;
        var properties = schema.GetProperty("properties");

        properties.TryGetProperty("windKmh", out _).Should().BeTrue();
        properties.TryGetProperty("controlTxPowerMw", out _).Should().BeTrue();
        properties.GetProperty("windKmh").GetProperty("anyOf").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task Temperature_and_altitude_reach_the_estimator()
    {
        const string parts = """[{"id":"wing","qty":1},{"id":"pack","qty":1}]""";
        async Task<JsonElement> At(double temperatureC, double altitudeM) =>
            JsonDocument.Parse(await _tools.DispatchAsync("estimate_build", JsonDocument.Parse(
                $$"""
                {"parts":{{parts}},"payloadG":null,"missionPreset":null,"cruiseSpeedKmh":null,"windKmh":null,"controlTxPowerMw":null,
                 "temperatureC":{{Json(temperatureC)}},"altitudeM":{{Json(altitudeM)}}}
                """).RootElement, CancellationToken.None)).RootElement;

        var standard = await At(15, 0);
        var hotAndHigh = await At(30, 1500);

        standard.GetProperty("airDensityKgM3").GetDouble().Should().Be(1.225);
        hotAndHigh.GetProperty("airDensityKgM3").GetDouble().Should().BeLessThan(1.0);
        hotAndHigh.GetProperty("stallSpeedKmh").GetDouble().Should().BeGreaterThan(standard.GetProperty("stallSpeedKmh").GetDouble());
        hotAndHigh.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()).Should().Contain(a => a!.Contains("Air density"));
    }

    [Fact]
    public async Task An_altitude_without_a_temperature_uses_the_standard_temperature_at_that_altitude()
    {
        var result = JsonDocument.Parse(await _tools.DispatchAsync("estimate_build", JsonDocument.Parse(
            """
            {"parts":[{"id":"wing","qty":1},{"id":"pack","qty":1}],"payloadG":null,"missionPreset":null,"cruiseSpeedKmh":null,
             "windKmh":null,"controlTxPowerMw":null,"temperatureC":15,"altitudeM":2000}
            """).RootElement, CancellationToken.None)).RootElement;

        result.GetProperty("airDensityKgM3").GetDouble().Should().BeApproximately(1.007, 0.002);
    }

    [Fact]
    public void Temperature_and_altitude_are_plain_numbers_so_they_cost_no_union_typed_parameter()
    {
        var properties = JsonDocument.Parse(ToolSchemas.All.Single(t => t.Name == "estimate_build").InputSchemaJson).RootElement.GetProperty("properties");

        properties.GetProperty("temperatureC").GetProperty("type").GetString().Should().Be("number");
        properties.GetProperty("altitudeM").GetProperty("type").GetString().Should().Be("number");
    }

    [Fact]
    public void All_tool_schemas_together_stay_under_the_api_limit_of_16_union_typed_parameters()
    {
        // Strict tools share the structured-output compiler limit: more than 16 union-typed parameters is a 400.
        var unions = ToolSchemas.All.Sum(t => CountAnyOf(JsonDocument.Parse(t.InputSchemaJson).RootElement));

        unions.Should().BeLessThanOrEqualTo(16);
    }

    private static int CountAnyOf(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Sum(p => (p.NameEquals("anyOf") ? 1 : 0) + CountAnyOf(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Sum(CountAnyOf),
        _ => 0,
    };
}
