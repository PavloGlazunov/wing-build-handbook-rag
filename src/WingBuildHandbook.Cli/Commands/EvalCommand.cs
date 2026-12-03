using Anthropic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Eval;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Infrastructure.Claude;

namespace WingBuildHandbook.Cli.Commands;

/// <summary>eval [path/to/questions.jsonl] [--only id1,id2] — runs each case through a fresh conversation and prints pass/fail.</summary>
public static class EvalCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        // The value after --only is not the file path.
        var path = args.Skip(1).Where((a, i) => !a.StartsWith("--") && (i == 0 || args[i] != "--only"))
                       .FirstOrDefault() ?? Path.Combine("eval", "questions.jsonl");
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"eval file not found: {path}");
            return 2;
        }

        var only = args.SkipWhile(a => a != "--only").Skip(1).FirstOrDefault();
        var cases = EvalCase.Filter(EvalCase.ParseJsonl(await File.ReadAllTextAsync(path, ct)),
            only is null ? [] : only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var tools = services.GetRequiredService<AdvisorTools>();
        var client = services.GetRequiredService<Lazy<AnthropicClient>>().Value;
        var options = services.GetRequiredService<ClaudeOptions>();
        var agent = ClaudeAdvisor.Create(client, options, tools, logger: services.GetRequiredService<ILoggerFactory>().CreateLogger<AdvisorAgent>());

        var passed = 0;
        var totalUsage = new TokenUsage();
        // "ungr" counts citations and pad names the retrieved chunks do not back up; it does not affect pass/fail.
        Console.WriteLine($"{"id",-22} {"pass",-5} {"ungr",-5} missing facts");
        foreach (var (evalCase, index) in cases.Select((c, i) => (c, i + 1)))
        {
            agent.Reset();
            // Overwritten by the result line; a case takes 30–60 s, so show which one is running.
            Console.Write($"{evalCase.Id,-22} running {index}/{cases.Count}…\r");
            string answer;
            try
            {
                answer = await agent.AskAsync(evalCase.Question, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Console.WriteLine($"{evalCase.Id,-22} {"ERR",-5} {"",-5} {e.Message}");
                continue;
            }

            totalUsage += agent.TurnUsage;
            var result = EvalScorer.ScoreCase(answer, evalCase);
            var pass = result.Pass;
            if (pass) passed++;
            var problems = result.Missing.Concat(result.Forbidden.Select(f => $"(forbidden) {f}"));
            var grounding = agent.LastGrounding;
            var ungrounded = (grounding?.UnresolvedCitations.Count ?? 0) + (grounding?.UnsupportedTokens.Count ?? 0);
            Console.WriteLine($"{evalCase.Id,-22} {(pass ? "ok" : "FAIL"),-5} {ungrounded,-5} {string.Join(", ", problems),-12}");
            if (args.Contains("--verbose") && grounding is { IsClean: false })
                Console.WriteLine("  ungrounded: " + string.Join(", ", grounding.UnresolvedCitations.Concat(grounding.UnsupportedTokens)));
            if (args.Contains("--verbose"))
            {
                Console.WriteLine("  Q: " + evalCase.Question);
                Console.WriteLine("  A: " + answer.ReplaceLineEndings(" ").Trim());
            }
        }

        var percent = cases.Count == 0 ? 0 : passed * 100 / cases.Count;
        Console.WriteLine($"\n{passed}/{cases.Count} passed ({percent} %)");
        var cost = totalUsage.Cost(options.Pricing) is { } dollars ? $", ${dollars:0.00}" : "";
        Console.WriteLine($"tokens: in {totalUsage.Input} / out {totalUsage.Output} / cache read {totalUsage.CacheRead} / cache write {totalUsage.CacheWrite}{cost}");
        return 0;
    }
}
