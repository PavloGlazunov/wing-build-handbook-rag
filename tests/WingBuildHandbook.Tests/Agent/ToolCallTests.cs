using FluentAssertions;
using WingBuildHandbook.Core.Agent;

namespace WingBuildHandbook.Tests.Agent;

public class ToolCallTests
{
    [Fact]
    public void Null_fields_are_left_out_of_the_displayed_input()
    {
        var call = new ToolCall("find_components", """{"type":"Gps","nameContains":null,"maxWeightGrams":null}""");

        call.CompactInput.Should().Be("""{"type":"Gps"}""");
    }

    [Fact]
    public void Null_fields_are_left_out_of_nested_objects_and_arrays_too()
    {
        var call = new ToolCall("plan_wiring", """{"parts":[{"id":"a","qty":1,"note":null},{"id":"b","qty":2}],"extra":null}""");

        call.CompactInput.Should().Be("""{"parts":[{"id":"a","qty":1},{"id":"b","qty":2}]}""");
    }

    [Fact]
    public void False_zero_and_empty_string_are_kept_because_they_are_real_values()
    {
        var call = new ToolCall("x", """{"a":false,"b":0,"c":"","d":null}""");

        call.CompactInput.Should().Be("""{"a":false,"b":0,"c":""}""");
    }

    [Fact]
    public void Size_propulsion_arguments_left_at_not_given_are_dropped()
    {
        var call = new ToolCall("size_propulsion",
            """
            {"parts":[],"auwG":4500,"payloadG":0,"wingAreaDm2":60,"wingspanMm":1750,"liftCoefficient":0,"targetStallKmh":0,"cells":8,
             "motorCount":2,"missionPreset":"Sport","targetSpeedKmh":0,"maxPropDiameterIn":0,"flightTimeMin":0,"temperatureC":25,"altitudeM":500}
            """);

        call.CompactInput.Should().Be(
            """{"auwG":4500,"wingAreaDm2":60,"wingspanMm":1750,"cells":8,"motorCount":2,"missionPreset":"Sport","temperatureC":25,"altitudeM":500}""");
    }

    [Fact]
    public void Standard_atmosphere_is_dropped_but_a_stated_temperature_at_sea_level_is_kept()
    {
        new ToolCall("size_propulsion", """{"parts":[{"id":"wing","qty":1}],"auwG":0,"temperatureC":15,"altitudeM":0}""")
            .CompactInput.Should().Be("""{"parts":[{"id":"wing","qty":1}]}""");
        new ToolCall("size_propulsion", """{"auwG":1000,"temperatureC":30,"altitudeM":0}""")
            .CompactInput.Should().Be("""{"auwG":1000,"temperatureC":30,"altitudeM":0}""");
        new ToolCall("estimate_build", """{"parts":[{"id":"wing","qty":1}],"windKmh":0,"temperatureC":15,"altitudeM":0}""")
            .CompactInput.Should().Be("""{"parts":[{"id":"wing","qty":1}],"windKmh":0}""");
    }

    [Fact]
    public void A_stated_zero_degree_temperature_stays_visible()
    {
        new ToolCall("size_propulsion", """{"auwG":1000,"payloadG":0,"temperatureC":0,"altitudeM":300}""")
            .CompactInput.Should().Be("""{"auwG":1000,"temperatureC":0,"altitudeM":300}""");
    }

    [Fact]
    public void Input_with_nothing_but_nulls_shows_as_an_empty_object()
    {
        new ToolCall("x", """{"a":null}""").CompactInput.Should().Be("{}");
    }

    [Fact]
    public void Text_that_is_not_json_is_shown_as_it_is()
    {
        new ToolCall("x", "not json").CompactInput.Should().Be("not json");
    }

    [Fact]
    public void Non_ascii_text_is_not_escaped()
    {
        new ToolCall("x", """{"q":"Куди паяти GPS"}""").CompactInput.Should().Be("""{"q":"Куди паяти GPS"}""");
    }

    [Fact]
    public void Non_ascii_text_given_as_escapes_is_shown_readable()
    {
        new ToolCall("x", "{\"q\":\"\u041a\u0443\u0434\u0438\"}").CompactInput.Should().Be("""{"q":"Куди"}""");
    }
}
