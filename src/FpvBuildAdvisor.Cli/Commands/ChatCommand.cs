using Anthropic;
using FpvBuildAdvisor.Core.Agent;
using FpvBuildAdvisor.Core.Claude;
using Microsoft.Extensions.DependencyInjection;

namespace FpvBuildAdvisor.Cli.Commands;

/// <summary>Interactive advisor. Commands: /reset, /sources, /quit. --debug prints token usage per turn.</summary>
public static class ChatCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        var debug = args.Contains("--debug");
        var tools = services.GetRequiredService<AdvisorTools>();
        var client = services.GetRequiredService<Lazy<AnthropicClient>>().Value;
        var agent = AdvisorAgent.Create(client, services.GetRequiredService<ClaudeOptions>(), tools, call => Dim($"  ⚙ {call.Name} {Shorten(call.InputJson)}"));

        Console.WriteLine("FpvBuildAdvisor chat. /reset clears history, /sources lists retrieved chunks, /quit exits.");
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
                var answer = await agent.AskAsync(line, ct);
                Console.WriteLine();
                Console.WriteLine(answer);
                if (agent.LastGrounding is { IsClean: false } grounding)
                    Dim($"  ⚠ not found in retrieved sources: {string.Join(", ", grounding.UnresolvedCitations.Concat(grounding.UnsupportedTokens))}");
                if (debug && agent.LastUsage is { } u)
                    Dim($"  usage: in {u.InputTokens} / out {u.OutputTokens} / cache read {u.CacheReadInputTokens} / cache write {u.CacheCreationInputTokens}");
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
