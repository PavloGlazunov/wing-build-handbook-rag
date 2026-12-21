using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Infrastructure.Claude;

namespace WingBuildHandbook.Cli.Commands;

/// <summary>Interactive advisor. Commands: /reset, /sources, /quit. --debug prints token usage per turn; --local answers with the Ollama model (OllamaChat section) instead of Claude.</summary>
public static class ChatCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        var debug = args.Contains("--debug");
        var tools = services.GetRequiredService<AdvisorTools>();
        var local = args.Contains("--local");
        var options = services.GetRequiredService<ClaudeOptions>();
        // The answer streams to the console as it is written; this is the text of the round in progress.
        var streamed = new System.Text.StringBuilder();
        void OnToolCall(ToolCall call)
        {
            // The text so far was the lead-in to this call.
            if (streamed.Length > 0 && streamed[^1] != '\n') Console.WriteLine();
            streamed.Clear();
            Dim($"  ⚙ {call.Name} {Shorten(call.CompactInput)}");
        }

        void OnRetry()
        {
            if (streamed.Length > 0 && streamed[^1] != '\n') Console.WriteLine();
            streamed.Clear();
            Dim("  ↻ a citation matches no retrieved page; answering again");
        }

        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger<AdvisorAgent>();
        // The local model does not stream: its answer is printed whole when the turn ends.
        var conversation = Conversations.Create(services, local, tools, OnToolCall, piece =>
        {
            streamed.Append(piece);
            Console.Write(piece);
        });
        var agent = new AdvisorAgent(tools, conversation, logger, OnRetry);

        Console.WriteLine("WingBuildHandbook chat. /reset clears history, /sources lists retrieved chunks, /quit exits.");
        while (!ct.IsCancellationRequested)
        {
            Console.Write("\n> ");
            var line = Console.ReadLine();
            if (line is null) break;
            line = line.Trim();
            if (line.Length == 0) continue;

            switch (line)
            {
                case "/quit" or "/exit":
                    return 0;
                case "/reset":
                    agent.Reset();
                    Console.WriteLine("history cleared");
                    continue;
                case "/sources":
                    if (tools.LastSources.Count == 0) Console.WriteLine("no sources retrieved in the last answer");
                    foreach (var s in tools.LastSources.Distinct())
                        Console.WriteLine($"  {s.Source}{(s.Page is { } p ? $" p.{p}" : "")}{(s.ComponentId is { } c ? $" [{c}]" : "")}");
                    continue;
            }

            try
            {
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                streamed.Clear();
                var answer = await agent.AskAsync(line, ct);
                stopwatch.Stop();
                // What was streamed is already on screen; print only what the agent added (a "[truncated]" or "[declined]" note).
                var shown = streamed.ToString().Trim();
                Console.WriteLine();
                answer = answer.Trim();
                var rest = answer.StartsWith(shown, StringComparison.Ordinal) ? answer[shown.Length..].Trim() : answer;
                if (rest.Length > 0) Console.WriteLine(rest);
                if (agent.LastGrounding is { IsClean: false } grounding)
                    Dim($"  ⚠ not found in retrieved sources: {string.Join(", ", grounding.UnresolvedCitations.Concat(grounding.UnsupportedTokens))}");
                if (debug)
                {
                    // Whole turn (all tool rounds), not just the last request.
                    var u = agent.TurnUsage;
                    var cost = !local && u.Cost(options.Pricing) is { } dollars ? $" / ${dollars:0.000}" : "";
                    Dim($"  usage: in {u.Input} / out {u.Output} / cache read {u.CacheRead} / cache write {u.CacheWrite} / {stopwatch.Elapsed.TotalSeconds:0.0} s{cost}");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"error: {e.Message}");
            }
        }
        return 0;
    }

    private static void Dim(string text)
    {
        var previous = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine(text);
        Console.ForegroundColor = previous;
    }

    private static string Shorten(string json) => json.Length <= 160 ? json : json[..160] + "…";
}
