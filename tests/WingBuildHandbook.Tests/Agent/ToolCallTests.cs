using FluentAssertions;
using WingBuildHandbook.Core.Agent;

namespace WingBuildHandbook.Tests.Agent;

public class ToolCallTests
{
    [Fact]
    public void CompactInput_NullFields_AreLeftOut()
    {
        // Arrange
        var call = new ToolCall("find_components", """{"type":"Gps","nameContains":null,"maxWeightGrams":null}""");

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be("""{"type":"Gps"}""");
    }

    [Fact]
    public void CompactInput_NullFieldsInNestedObjectsAndArrays_AreLeftOut()
    {
        // Arrange
        var call = new ToolCall("plan_wiring", """{"parts":[{"id":"a","qty":1,"note":null},{"id":"b","qty":2}],"extra":null}""");

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be("""{"parts":[{"id":"a","qty":1},{"id":"b","qty":2}]}""");
    }

    [Fact]
    public void CompactInput_FalseZeroAndEmptyString_AreKept()
    {
        // Arrange
        var call = new ToolCall("x", """{"a":false,"b":0,"c":"","d":null}""");

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be("""{"a":false,"b":0,"c":""}""");
    }

    [Fact]
    public void CompactInput_SizePropulsionArgumentsAtNotGivenValue_AreDropped()
    {
        // Arrange
        var call = new ToolCall("size_propulsion",
            """
            {"parts":[],"auwG":4500,"payloadG":0,"wingAreaDm2":60,"wingspanMm":1750,"liftCoefficient":0,"targetStallKmh":0,"cells":8,
             "motorCount":2,"missionPreset":"Sport","targetSpeedKmh":0,"maxPropDiameterIn":0,"flightTimeMin":0,"temperatureC":25,"altitudeM":500}
            """);

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be(
            """{"auwG":4500,"wingAreaDm2":60,"wingspanMm":1750,"cells":8,"motorCount":2,"missionPreset":"Sport","temperatureC":25,"altitudeM":500}""");
    }

    [Fact]
    public void CompactInput_StandardAtmosphereDefaults_AreDroppedWhileStatedSeaLevelTemperatureIsKept()
    {
        // Arrange
        var standardPropulsion = new ToolCall("size_propulsion", """{"parts":[{"id":"wing","qty":1}],"auwG":0,"temperatureC":15,"altitudeM":0}""");
        var statedPropulsion = new ToolCall("size_propulsion", """{"auwG":1000,"temperatureC":30,"altitudeM":0}""");
        var standardEstimate = new ToolCall("estimate_build", """{"parts":[{"id":"wing","qty":1}],"windKmh":0,"temperatureC":15,"altitudeM":0}""");

        // Act
        var standardPropulsionInput = standardPropulsion.CompactInput;
        var statedPropulsionInput = statedPropulsion.CompactInput;
        var standardEstimateInput = standardEstimate.CompactInput;

        // Assert
        standardPropulsionInput.Should().Be("""{"parts":[{"id":"wing","qty":1}]}""");
        statedPropulsionInput.Should().Be("""{"auwG":1000,"temperatureC":30,"altitudeM":0}""");
        standardEstimateInput.Should().Be("""{"parts":[{"id":"wing","qty":1}],"windKmh":0}""");
    }

    [Fact]
    public void CompactInput_StatedZeroDegreeTemperature_StaysVisible()
    {
        // Arrange
        var call = new ToolCall("size_propulsion", """{"auwG":1000,"payloadG":0,"temperatureC":0,"altitudeM":300}""");

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be("""{"auwG":1000,"temperatureC":0,"altitudeM":300}""");
    }

    [Fact]
    public void CompactInput_OnlyNulls_ReturnsEmptyObject()
    {
        // Arrange
        var call = new ToolCall("x", """{"a":null}""");

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be("{}");
    }

    [Fact]
    public void CompactInput_TextThatIsNotJson_IsShownAsItIs()
    {
        // Arrange
        var call = new ToolCall("x", "not json");

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be("not json");
    }

    [Fact]
    public void CompactInput_NonAsciiText_IsNotEscaped()
    {
        // Arrange
        var call = new ToolCall("x", """{"q":"Куди паяти GPS"}""");

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be("""{"q":"Куди паяти GPS"}""");
    }

    [Fact]
    public void CompactInput_NonAsciiTextGivenAsEscapes_IsShownReadable()
    {
        // Arrange
        var call = new ToolCall("x", "{\"q\":\"\u041a\u0443\u0434\u0438\"}");

        // Act
        var result = call.CompactInput;

        // Assert
        result.Should().Be("""{"q":"Куди"}""");
    }
}
