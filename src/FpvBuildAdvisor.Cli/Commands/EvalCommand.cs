using Anthropic;
using FpvBuildAdvisor.Core.Agent;
using FpvBuildAdvisor.Core.Claude;
using FpvBuildAdvisor.Core.Eval;
using Microsoft.Extensions.DependencyInjection;

namespace FpvBuildAdvisor.Cli.Commands;

/// <summary>eval [path/to/questions.jsonl] — runs each case through a fresh conversation and prints pass/fail.</summary>
public static class EvalCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        var path = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--")) ?? Path.Combine("eval", "questions.jsonl");
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"eval file not found: {path}");
            return 2;
        }

        var cases = EvalCase.ParseJsonl(await File.ReadAllTextAsync(path, ct));
        var tools = services.GetRequiredService<AdvisorTools>();
        var client = services.GetRequiredService<Lazy<AnthropicClient>>().Value;
        var agent = AdvisorAgent.Create(client, services.GetRequiredService<ClaudeOptions>(), tools);

        var passed = 0;
        Console.WriteLine($"{"id",-18} {"pass",-5} missing facts");
        foreach (var (evalCase, index) in cases.Select((c, i) => (c, i + 1)))
        {
            agent.Reset();
            // Overwritten by the result line; a case takes 30–60 s, so show which one is running.
            Console.Write($"{evalCase.Id,-18} running {index}/{cases.Count}…\r");
            string answer;
            try
            {
                answer = await agent.AskAsync(evalCase.Question, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Console.WriteLine($"{evalCase.Id,-18} {"ERR",-5} {e.Message}");
                continue;
            }

            var (pass, missing) = EvalScorer.Score(answer, evalCase.ExpectedFacts);
            if (pass) passed++;
            Console.WriteLine($"{evalCase.Id,-18} {(pass ? "ok" : "FAIL"),-5} {string.Join(", ", missing),-12}");
            if (args.Contains("--verbose"))
            {
                Console.WriteLine("  Q: " + evalCase.Question);
                Console.WriteLine("  A: " + answer.ReplaceLineEndings(" ").Trim());
            }
        }

        var percent = cases.Count == 0 ? 0 : passed * 100 / cases.Count;
        Console.WriteLine($"\n{passed}/{cases.Count} passed ({percent} %)");
        return 0;
    }
}
