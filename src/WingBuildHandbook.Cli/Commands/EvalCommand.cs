using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Eval;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Infrastructure.Claude;

namespace WingBuildHandbook.Cli.Commands;

/// <summary>
/// eval [path/to/questions.jsonl] [--only id1,id2] [--record | --replay] [--local] [--cassettes dir] [--verbose] — runs each case through a fresh
/// conversation and prints pass/fail. <c>--record</c> also saves what the model did per case; <c>--replay</c> plays those files back
/// with no model call (tools, grounding and scoring still run). <c>--local</c> answers with the Ollama model (OllamaChat section) instead of Claude.
/// Exit code 1 when a case could not be run (it counts as not passed); 2 for bad arguments.
/// </summary>
public static class EvalCommand
{
    private static readonly string[] ValueFlags = ["--only", "--cassettes"];

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        var path = args.Skip(1).Where((a, i) => !a.StartsWith("--", StringComparison.Ordinal) && (i == 0 || !ValueFlags.Contains(args[i]))).FirstOrDefault()
                   ?? Path.Combine("eval", "questions.jsonl");
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"eval file not found: {path}");
            return 2;
        }

        var local = args.Contains("--local");
        var record = args.Contains("--record");
        var replay = args.Contains("--replay");
        if (record && replay)
        {
            Console.Error.WriteLine("--record and --replay cannot be combined");
            return 2;
        }
        if (local && replay)
        {
            Console.Error.WriteLine("--local and --replay cannot be combined: a replay calls no model");
            return 2;
        }
        if (local && record)
        {
            // A cassette is the Claude answer a replay is judged against; a weak local model must not overwrite it.
            Console.Error.WriteLine("--local and --record cannot be combined: cassettes hold Claude's answers");
            return 2;
        }

        var cassetteDir = Value(args, "--cassettes") ?? Path.Combine("eval", "cassettes");
        var only = Value(args, "--only");
        var cases = EvalCase.Filter(EvalCase.ParseJsonl(await File.ReadAllTextAsync(path, ct)),
            only is null ? [] : only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var tools = services.GetRequiredService<AdvisorTools>();
        // The scorer reads which components search_docs targeted; replay dispatches the recorded calls, so it fills the trace too.
        tools.TraceInvocations = true;
        var options = services.GetRequiredService<ClaudeOptions>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger<AdvisorAgent>();
        if (record) Directory.CreateDirectory(cassetteDir);

        var tally = new EvalTally();
        var totalUsage = new TokenUsage();
        // "ungr" counts citations and pad names the retrieved chunks do not back up; it does not affect pass/fail.
        Console.WriteLine($"{"id",-22} {"pass",-5} {"ungr",-5} missing facts");
        foreach (var (evalCase, index) in cases.Select((c, i) => (c, i + 1)))
        {
            AdvisorAgent agent;
            RecordingConversation? recorder = null;
            ReplayConversation? player = null;
            if (replay)
            {
                var file = Path.Combine(cassetteDir, Cassette.FileName(evalCase.Id));
                if (!File.Exists(file))
                {
                    tally.Skip();
                    Console.WriteLine($"{evalCase.Id,-22} {"SKIP",-5} {"",-5} no cassette: {file}");
                    continue;
                }

                Cassette cassette;
                try
                {
                    cassette = Cassette.Parse(await File.ReadAllTextAsync(file, ct));
                }
                catch (JsonException e)
                {
                    tally.Error();
                    Console.WriteLine($"{evalCase.Id,-22} {"ERR",-5} {"",-5} unreadable cassette ({e.Message}); record again: {file}");
                    continue;
                }

                if (cassette.Question != evalCase.Question)
                {
                    tally.Skip();
                    Console.WriteLine($"{evalCase.Id,-22} {"SKIP",-5} {"",-5} cassette is for another question; record again");
                    continue;
                }

                player = new ReplayConversation(cassette, tools);
                agent = new AdvisorAgent(tools, player, logger);
            }
            else
            {
                var conversation = Conversations.Create(services, local, tools);
                if (record) recorder = new RecordingConversation(conversation, tools);
                agent = new AdvisorAgent(tools, recorder ?? conversation, logger);
            }

            agent.Reset();
            // Overwritten by the result line; a live case takes 30–60 s, so show which one is running.
            Console.Write($"{evalCase.Id,-22} running {index}/{cases.Count}…\r");
            string answer;
            try
            {
                answer = await agent.AskAsync(evalCase.Question, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                tally.Error();
                Console.WriteLine($"{evalCase.Id,-22} {"ERR",-5} {"",-5} {e.Message}");
                continue;
            }

            totalUsage += agent.TurnUsage;
            var result = EvalScorer.ScoreCase(answer, evalCase, tools.Invocations);
            var pass = result.Pass;
            tally.Scored(pass);
            var problems = result.Missing.Concat(result.Forbidden.Select(f => $"(forbidden) {f}")).Concat(result.NotSearched.Select(id => $"(not searched) {id}"));
            var grounding = agent.LastGrounding;
            var ungrounded = (grounding?.UnresolvedCitations.Count ?? 0) + (grounding?.UnsupportedTokens.Count ?? 0);
            Console.WriteLine($"{evalCase.Id,-22} {(pass ? "ok" : "FAIL"),-5} {ungrounded,-5} {string.Join(", ", problems),-12}");
            if (player is { Drift.Count: > 0 })
                Console.WriteLine("  drift (differs from the recording; record again): " + string.Join(", ", player.Drift.Distinct()));
            if (recorder is not null)
            {
                var cassette = recorder.ToCassette(evalCase.Id, evalCase.Question, Conversations.ModelName(services, local), DateTimeOffset.UtcNow);
                await File.WriteAllTextAsync(Path.Combine(cassetteDir, Cassette.FileName(evalCase.Id)), cassette.ToJson(), ct);
            }
            if (args.Contains("--verbose") && grounding is { IsClean: false })
                Console.WriteLine("  ungrounded: " + string.Join(", ", grounding.UnresolvedCitations.Concat(grounding.UnsupportedTokens)));
            if (args.Contains("--verbose"))
            {
                Console.WriteLine("  Q: " + evalCase.Question);
                Console.WriteLine("  A: " + answer.ReplaceLineEndings(" ").Trim());
            }
        }

        Console.WriteLine("\n" + tally.Summary());
        if (!replay)
        {
            var cost = !local && totalUsage.Cost(options.Pricing) is { } dollars ? $", ${dollars:0.00}" : "";
            Console.WriteLine($"tokens: in {totalUsage.Input} / out {totalUsage.Output} / cache read {totalUsage.CacheRead} / cache write {totalUsage.CacheWrite}{cost}");
        }
        return tally.ExitCode;
    }

    private static string? Value(string[] args, string flag) => args.SkipWhile(a => a != flag).Skip(1).FirstOrDefault();
}
