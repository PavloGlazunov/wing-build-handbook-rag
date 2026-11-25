using System.Text.Json;
using FluentAssertions;
using FpvBuildAdvisor.Core.Catalog;

namespace FpvBuildAdvisor.Tests.Catalog;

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
    public void Schema_covers_every_component_json_property()
    {
        var sample = new Component { Id = "x", Name = "X", Type = ComponentType.Other };
        var componentProperties = JsonDocument.Parse(CatalogJson.Serialize(sample)).RootElement
            .EnumerateObject().Select(p => p.Name).ToList();
        var schemaProperties = Schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();

        schemaProperties.Should().BeEquivalentTo(componentProperties);
    }

    [Fact]
    public void Enum_properties_list_the_c_sharp_enum_names()
    {
        var typeEnum = Schema.GetProperty("properties").GetProperty("type").GetProperty("enum")
            .EnumerateArray().Select(e => e.GetString()).ToList();

        typeEnum.Should().BeEquivalentTo(Enum.GetNames<ComponentType>());

        var preset = Schema.GetProperty("properties").GetProperty("missionPreset");
        preset.GetProperty("anyOf").EnumerateArray()
            .Select(e => e.TryGetProperty("type", out var t) ? t.GetString() : null)
            .Should().Contain("null");
    }
}
