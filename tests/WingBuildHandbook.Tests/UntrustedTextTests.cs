using FluentAssertions;
using WingBuildHandbook.Core;

namespace WingBuildHandbook.Tests;

public class UntrustedTextTests
{
    [Fact]
    public void Clean_makes_one_line_without_brackets_backticks_or_control_characters()
    {
        UntrustedText.Clean("a\r\nb [c]  `d`\te").Should().Be("a b c d e");
    }

    [Fact]
    public void Clean_cuts_to_the_given_length_and_marks_the_cut()
    {
        UntrustedText.Clean(new string('x', 70)).Should().Be(new string('x', 60) + "…");
        UntrustedText.Clean("abcdef", 3).Should().Be("abc…");
        UntrustedText.Clean("abc", 3).Should().Be("abc");
    }
}
