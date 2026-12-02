using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Core.Agent;

public enum ChatRole { User, Assistant, Error }

/// <summary>One line of the conversation as a UI shows it; the assistant entry carries what the turn did.</summary>
public sealed record ChatEntry(
    ChatRole Role,
    string Text,
    IReadOnlyList<ToolCall> ToolCalls,
    IReadOnlyList<SourceRef> Sources,
    GroundingReport? Grounding,
    TokenUsage Usage,
    TimeSpan Elapsed,
    decimal? Cost)
{
    public static ChatEntry Simple(ChatRole role, string text) =>
        new(role, text, [], [], null, default, TimeSpan.Zero, null);
}
