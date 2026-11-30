using FluentAssertions;
using FpvBuildAdvisor.Core.Agent;

namespace FpvBuildAdvisor.Tests.Agent;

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
