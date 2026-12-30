using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Cli;
using WingBuildHandbook.Cli.Commands;

Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.InputEncoding = System.Text.Encoding.UTF8;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

var command = args.FirstOrDefault();
if (command is null or "--help" or "-h")
{
    Console.WriteLine("""
        WingBuildHandbook

          ingest [--force-catalog] [--vision-all] [--force-embed] [--chunking structural|semantic|small-to-big] [--semantic-percentile 90] [--child-chars 800] [--tables]  index data/ into Qdrant (unchanged documents are skipped), extract catalog JSON
          extract-pinouts [--component <id>] [--force]  add pads to catalog files from the cached datasheet transcriptions
          check-targets [--component <id>]          compare catalog pinouts with the iNav target files fetched by scripts/fetch-inav-targets.ps1 (no model calls, writes nothing)
          search "<query>" [--type datasheet|guide|diagram] [--component <id>] [--top 5] [--mode dense|hybrid|auto] [--rerank]
          chat [--local]                            interactive advisor (--local: the Ollama model of the OllamaChat section instead of Claude)
          eval [--only id1,id2] [--record|--replay] [--local] [--cassettes dir]  run eval/questions.jsonl (all cases, or just the named ones to save money); --record saves the model's tool calls and answers per case, --replay plays them back with no model call; --local uses the Ollama model
          eval-retrieval [--mode dense|hybrid|auto] [--top 5] [--no-diagrams] [--rerank] [--route] [--expand] [--expand-sparse] [--report f.md]  recall@k and MRR of search on eval/retrieval.jsonl (no Claude calls)

        Configuration: src/WingBuildHandbook.Cli/appsettings.json, user secrets, environment variables.
        Embeddings: Embeddings:Provider = Vertex (default) or Ollama (local bge-m3, start it with .\podman\ollama.ps1). Each provider has its own Qdrant collection.
        Credentials: `gcloud auth application-default login` for embeddings and Claude on Vertex (Gcp:ProjectId, Claude:Region).
        Claude:Provider = Vertex (default), Anthropic, Bedrock or Foundry; model ids are the platform's own (Claude:Model; Claude:FallbackModel is on by default for Vertex only).
        Anthropic: user secret Anthropic:ApiKey (or ANTHROPIC_API_KEY env var).
        Bedrock: Bedrock:Region + user secret Bedrock:ApiKey (or AWS_BEARER_TOKEN_BEDROCK), or the AWS credential chain (aws configure / sso login).
        Foundry: Foundry:Resource + user secret Foundry:ApiKey (or ANTHROPIC_FOUNDRY_API_KEY), or Microsoft Entra ID (az login).
        """);
    return 0;
}

// One scope for the whole run: AdvisorTools keeps per-conversation state and is scoped.
// The host is never started, only disposed: that flushes the telemetry exporters before the process ends.
using var host = Composition.Build(args);
using var scope = host.Services.CreateScope();
var services = scope.ServiceProvider;
try
{
    return command switch
    {
        "ingest" => await IngestCommand.RunAsync(services, args, cts.Token),
        "extract-pinouts" => await ExtractPinoutsCommand.RunAsync(services, args, cts.Token),
        "check-targets" => await CheckTargetsCommand.RunAsync(services, args, cts.Token),
        "search" => await SearchCommand.RunAsync(services, args, cts.Token),
        "chat" => await ChatCommand.RunAsync(services, args, cts.Token),
        "eval" => await EvalCommand.RunAsync(services, args, cts.Token),
        "eval-retrieval" => await EvalRetrievalCommand.RunAsync(services, args, cts.Token),
        _ => Unknown(command),
    };
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("cancelled");
    return 130;
}
catch (Exception e) when (e is InvalidOperationException or InvalidDataException or ArgumentException or HttpRequestException or IOException or Grpc.Core.RpcException)
{
    // Configuration and connectivity problems (missing API key, bad catalog file, Vertex/Qdrant unreachable)
    // are reported without a stack trace.
    Console.Error.WriteLine($"error: {e.GetType().Name}: {e.Message}");
    return 1;
}

static int Unknown(string command)
{
    Console.Error.WriteLine($"unknown command '{command}'; run without arguments for usage");
    return 2;
}
