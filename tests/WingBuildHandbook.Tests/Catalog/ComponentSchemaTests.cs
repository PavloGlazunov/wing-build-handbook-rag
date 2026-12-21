using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class ComponentSchemaTests
{
    private static readonly JsonElement Schema = JsonDocument.Parse(ComponentSchema.Json).RootElement;

    [Fact]
    public void Json_Schema_IsObjectWithoutAdditionalProperties()
    {
        // Arrange
        var schema = Schema;

        // Act
        var type = schema.GetProperty("type").GetString();
        var additionalProperties = schema.GetProperty("additionalProperties").GetBoolean();

        // Assert
        type.Should().Be("object");
        additionalProperties.Should().BeFalse();
    }

    [Fact]
    public void Json_EveryProperty_IsRequired()
    {
        // Arrange
        var properties = Schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();

        // Act
        var required = Schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();

        // Assert
        required.Should().BeEquivalentTo(properties);
    }

    [Fact]
    public void Json_SchemaProperties_AreSubsetOfComponentJsonProperties()
    {
        // Arrange
        var sample = new Component { Id = "x", Name = "X", Type = ComponentType.Other };

        // Act
        var componentProperties = JsonDocument.Parse(CatalogJson.Serialize(sample)).RootElement
            .EnumerateObject().Select(p => p.Name).ToList();
        var schemaProperties = Schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();

        // Assert
        componentProperties.Should().Contain(schemaProperties);
    }

    [Fact]
    public void Json_Schema_StaysUnderApiLimitOf16UnionTypedParameters()
    {
        // Arrange
        var schema = Schema;

        // Act
        var anyOfCount = CountAnyOf(schema);

        // Assert
        anyOfCount.Should().BeLessThanOrEqualTo(16);
    }

    [Fact]
    public void Json_Schema_LeavesHandWrittenBatteryMotorAndAirframeFieldsOut()
    {
        // Arrange
        var schema = Schema;

        // Act
        var properties = schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();

        // Assert
        properties.Should().NotContain(["capacityMah", "kv", "wingspanMm", "missionPreset", "sourceFile"]);
    }

    [Fact]
    public void Json_EnumProperties_ListTheCSharpEnumNames()
    {
        // Arrange
        var typeEnum = Schema.GetProperty("properties").GetProperty("type").GetProperty("enum")
            .EnumerateArray().Select(e => e.GetString()).ToList();

        // Act
        var band = Schema.GetProperty("properties").GetProperty("frequencyBand");
        var bandTypes = band.GetProperty("anyOf").EnumerateArray()
            .Select(e => e.TryGetProperty("type", out var t) ? t.GetString() : null);

        // Assert
        typeEnum.Should().BeEquivalentTo(Enum.GetNames<ComponentType>());
        bandTypes.Should().Contain("null");
    }

    private static int CountAnyOf(JsonElement node) => node.ValueKind switch
    {
        JsonValueKind.Object => node.EnumerateObject().Sum(p => (p.Name == "anyOf" ? 1 : 0) + CountAnyOf(p.Value)),
        JsonValueKind.Array => node.EnumerateArray().Sum(CountAnyOf),
        _ => 0,
    };
}
