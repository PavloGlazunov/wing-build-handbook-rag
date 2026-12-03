using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class ComponentSchemaTests
{
    private static readonly JsonElement Schema = JsonDocument.Parse(ComponentSchema.Json).RootElement;

    [Fact]
    public void Schema_is_an_object_without_additional_properties()
    {
        Schema.GetProperty("type").GetString().Should().Be("object");
        Schema.GetProperty("additionalProperties").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void Every_property_is_required()
    {
        var properties = Schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();
        var required = Schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();

        required.Should().BeEquivalentTo(properties);
    }

    [Fact]
    public void Schema_properties_are_a_subset_of_component_json_properties()
    {
        var sample = new Component { Id = "x", Name = "X", Type = ComponentType.Other };
        var componentProperties = JsonDocument.Parse(CatalogJson.Serialize(sample)).RootElement
            .EnumerateObject().Select(p => p.Name).ToList();
        var schemaProperties = Schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();

        componentProperties.Should().Contain(schemaProperties);
    }

    [Fact]
    public void Schema_stays_under_the_api_limit_of_16_union_typed_parameters()
    {
        CountAnyOf(Schema).Should().BeLessThanOrEqualTo(16);
    }

    [Fact]
    public void Schema_leaves_hand_written_battery_motor_and_airframe_fields_out()
    {
        var properties = Schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();

        properties.Should().NotContain(["capacityMah", "kv", "wingspanMm", "missionPreset", "sourceFile"]);
    }

    [Fact]
    public void Enum_properties_list_the_c_sharp_enum_names()
    {
        var typeEnum = Schema.GetProperty("properties").GetProperty("type").GetProperty("enum")
            .EnumerateArray().Select(e => e.GetString()).ToList();

        typeEnum.Should().BeEquivalentTo(Enum.GetNames<ComponentType>());

        var band = Schema.GetProperty("properties").GetProperty("frequencyBand");
        band.GetProperty("anyOf").EnumerateArray()
            .Select(e => e.TryGetProperty("type", out var t) ? t.GetString() : null)
            .Should().Contain("null");
    }

    private static int CountAnyOf(JsonElement node) => node.ValueKind switch
    {
        JsonValueKind.Object => node.EnumerateObject().Sum(p => (p.Name == "anyOf" ? 1 : 0) + CountAnyOf(p.Value)),
        JsonValueKind.Array => node.EnumerateArray().Sum(CountAnyOf),
        _ => 0,
    };
}
