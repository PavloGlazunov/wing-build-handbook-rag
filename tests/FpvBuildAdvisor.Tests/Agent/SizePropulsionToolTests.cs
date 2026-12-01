using System.Text.Json;
using FluentAssertions;
using FpvBuildAdvisor.Core.Agent;
using FpvBuildAdvisor.Core.Catalog;
using FpvBuildAdvisor.Tests.Fakes;

namespace FpvBuildAdvisor.Tests.Agent;

public class SizePropulsionToolTests : IDisposable
{
    private const string AllParts = """[{"id":"wing","qty":1},{"id":"pack","qty":1},{"id":"motor","qty":2}]""";

    private readonly string _dir = Directory.CreateTempSubdirectory("fpv-sizing").FullName;
    private readonly AdvisorTools _tools;

    public SizePropulsionToolTests()
    {
        File.WriteAllText(Path.Combine(_dir, "wing.json"), """
            {"id":"wing","name":"Wing","type":"Airframe","weightGrams":500,"wingspanMm":860,"wingAreaDm2":23,
             "liftCoefficientCl":1.0,"maxTakeoffWeightG":1500,"missionPreset":"Trainer"}
            """);
        File.WriteAllText(Path.Combine(_dir, "pack.json"), """
            {"id":"pack","name":"Pack","type":"Battery","weightGrams":500,"cellsMin":4,"cellsMax":4,
             "capacityMah":8000,"chemistry":"LiIon","nominalCellV":3.6}
            """);
        File.WriteAllText(Path.Combine(_dir, "motor.json"), """
            {"id":"motor","name":"Motor","type":"Motor","weightGrams":70,"kv":880,"maxCurrentA":32,"maxThrustG":1650,
             "propDiameterIn":10,"propPitchIn":4.7}
            """);
        File.WriteAllText(Path.Combine(_dir, "mystery.json"), """
            {"id":"mystery","name":"Mystery","type":"Camera"}
            """);
        _tools = new AdvisorTools(CatalogStore.Load(_dir), new FakeDocStore(), new FakeEmbeddingGenerator());
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>The sizing figures of a call, or the whole result when the tool reported an error.</summary>
    private async Task<JsonElement> Size(string parts = "[]", string overrides = "")
    {
        var result = await Call(parts, overrides);
        return result.TryGetProperty("sizing", out var sizing) ? sizing : result;
    }

    /// <summary>A full strict-schema call; every numeric argument is 0 ("not given") unless overridden.</summary>
    private async Task<JsonElement> Call(string parts = "[]", string overrides = "") =>
        JsonDocument.Parse(await _tools.DispatchAsync("size_propulsion", JsonDocument.Parse(
            $$"""
            {"parts":{{parts}},"auwG":0,"payloadG":0,"wingAreaDm2":0,"wingspanMm":0,"liftCoefficient":0,"targetStallKmh":0,"cells":0,
             "motorCount":0,"missionPreset":null,"targetSpeedKmh":0,"maxPropDiameterIn":0,"flightTimeMin":0,"temperatureC":15,"altitudeM":0
             {{(overrides.Length > 0 ? "," + overrides : "")}}}
            """, new JsonDocumentOptions { AllowTrailingCommas = true }).RootElement, CancellationToken.None)).RootElement;

    [Fact]
    public async Task Plain_numbers_size_an_airframe_that_is_not_in_the_catalog()
    {
        var result = await Size(overrides: """
            "auwG":4500,"wingAreaDm2":60,"wingspanMm":1750,"cells":8,"motorCount":2,"missionPreset":"Sport","temperatureC":25,"altitudeM":500
            """);

        result.GetProperty("airDensityKgM3").GetDouble().Should().BeApproximately(1.115, 0.001);
        result.GetProperty("stallSpeedKmh").GetDouble().Should().Be(41.3);
        result.GetProperty("missionPreset").GetString().Should().Be("Sport");
        result.GetProperty("requiredThrustPerMotorG").GetDouble().Should().BeApproximately(1800, 1e-6);
        result.GetProperty("propOptions").GetArrayLength().Should().Be(4);
        result.GetProperty("propOptions")[0].GetProperty("motorKv").GetDouble().Should().BeGreaterThan(0);
        result.GetProperty("existingMotor").ValueKind.Should().Be(JsonValueKind.Null);
        result.GetProperty("verificationHint").GetString().Should().Contain("propeller calculator");
    }

    [Fact]
    public async Task Catalog_parts_fill_in_what_the_request_leaves_out()
    {
        var result = await Size(AllParts, "\"payloadG\":100");

        result.GetProperty("auwG").GetDouble().Should().Be(500 + 500 + 2 * 70 + 100);
        result.GetProperty("wingAreaDm2").GetDouble().Should().Be(23);
        result.GetProperty("missionPreset").GetString().Should().Be("Trainer");
        result.GetProperty("motorCount").GetInt32().Should().Be(2);
        result.GetProperty("propOptions")[0].GetProperty("motorKv").GetDouble().Should().BeGreaterThan(0); // cells from the pack
        var motor = result.GetProperty("existingMotor");
        motor.GetProperty("motor").GetString().Should().Be("Motor");
        motor.GetProperty("loadedRpm").GetDouble().Should().BeApproximately(0.82 * 880 * 14.4, 5); // 4S Li-ion at 3.6 V, rounded to 10
        motor.GetProperty("thrust").GetString().Should().Be("Ok");
        motor.GetProperty("currentWithinMotorLimit").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Numbers_from_the_request_override_the_catalog()
    {
        var result = await Size(AllParts, """
            "auwG":2000,"wingAreaDm2":30,"cells":3,"motorCount":1,"missionPreset":"Sport"
            """);

        result.GetProperty("auwG").GetDouble().Should().Be(2000);
        result.GetProperty("wingAreaDm2").GetDouble().Should().Be(30);
        result.GetProperty("missionPreset").GetString().Should().Be("Sport");
        result.GetProperty("motorCount").GetInt32().Should().Be(1);
        result.GetProperty("existingMotor").GetProperty("loadedRpm").GetDouble().Should().BeApproximately(0.82 * 880 * 10.8, 5);
    }

    [Fact]
    public async Task Wanted_stall_speed_and_flight_time_reach_the_sizer()
    {
        var result = await Size(overrides: "\"auwG\":1200,\"targetStallKmh\":36,\"cells\":4,\"flightTimeMin\":30");

        result.GetProperty("requiredWingAreaDm2").GetDouble().Should().BeApproximately(19.2, 0.05);
        result.GetProperty("batteryCapacityMah").GetDouble().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Fifteen_degrees_at_sea_level_is_the_standard_atmosphere()
    {
        var result = await Size(overrides: "\"auwG\":1000,\"wingAreaDm2\":23");

        result.GetProperty("airDensityKgM3").GetDouble().Should().Be(1.225);
        result.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()).Should().NotContain(a => a!.Contains("Air density"));
    }

    [Fact]
    public async Task Unknown_all_up_weight_is_a_tool_error()
    {
        var result = await Size();

        result.GetProperty("error").GetString().Should().Contain("size_propulsion").And.Contain("all-up weight");
    }

    [Fact]
    public async Task Unknown_ids_and_parts_without_a_weight_are_reported()
    {
        var result = await Call("""[{"id":"wing","qty":1},{"id":"mystery","qty":1},{"id":"nope","qty":1}]""");

        result.GetProperty("unknownIds").EnumerateArray().Select(e => e.GetString()).Should().Equal("nope");
        result.GetProperty("markdown").GetString().Should().Contain("AUW 500 g");
        result.GetProperty("sizing").GetProperty("auwG").GetDouble().Should().Be(500);
        result.GetProperty("sizing").GetProperty("assumptions").EnumerateArray().Select(a => a.GetString())
            .Should().Contain(a => a!.Contains("Weight unknown for Mystery"));
    }

    [Fact]
    public async Task Result_carries_ready_markdown_rounded_figures_and_the_unknown_ids()
    {
        var result = await Call(overrides: """
            "auwG":4500,"wingAreaDm2":60,"wingspanMm":1750,"cells":8,"motorCount":2,"missionPreset":"Sport","temperatureC":25,"altitudeM":500
            """);

        var markdown = result.GetProperty("markdown").GetString();
        markdown.Should().Contain("| Stall speed | 41.3 km/h |");
        markdown.Should().Contain("| Propeller | RPM | Motor KV | Power | Current | ESC |");
        markdown.Should().Contain("| 12x8.5 | 8130 | 335 | 603 W | 20.4 A | ≥ 26 A |");
        result.GetProperty("unknownIds").GetArrayLength().Should().Be(0);
        result.GetProperty("sizing").GetProperty("stallSpeedKmh").GetRawText().Should().Be("41.3");
        result.GetProperty("sizing").GetProperty("assumptions").GetArrayLength().Should().BeGreaterThan(3);
    }

    [Fact]
    public void Schema_spends_one_nullable_parameter_and_takes_plain_numbers_for_the_rest()
    {
        var properties = JsonDocument.Parse(ToolSchemas.All.Single(t => t.Name == "size_propulsion").InputSchemaJson).RootElement.GetProperty("properties");

        properties.EnumerateObject().Where(p => p.Value.TryGetProperty("anyOf", out _)).Select(p => p.Name).Should().Equal("missionPreset");
        properties.GetProperty("auwG").GetProperty("type").GetString().Should().Be("number");
        properties.GetProperty("cells").GetProperty("type").GetString().Should().Be("integer");
        properties.GetProperty("parts").GetProperty("type").GetString().Should().Be("array");
    }
}
