namespace WingBuildHandbook.Chat.Ollama;

/// <summary>Settings of the local model that stands in for Claude in <c>chat --local</c> and <c>eval --local</c> (section <c>OllamaChat</c>).</summary>
public sealed class OllamaChatOptions
{
    public string Endpoint { get; set; } = "http://localhost:11434";

    /// <summary>A model with tool calling (<c>ollama show &lt;model&gt;</c> lists "tools" under capabilities): qwen3, qwen2.5, llama3.1.</summary>
    public string Model { get; set; } = "qwen3:8b";

    /// <summary>Context window in tokens. The system prompt and the seven tool schemas take about 6k, and Ollama's default (4k) would cut them off.</summary>
    public int NumCtx { get; set; } = 16384;

    public double Temperature { get; set; } = 0.2;

    /// <summary>Sent as <c>think</c> to models that can reason before answering; null leaves it to the model. Set false for speed on qwen3.</summary>
    public bool? Think { get; set; }
}
