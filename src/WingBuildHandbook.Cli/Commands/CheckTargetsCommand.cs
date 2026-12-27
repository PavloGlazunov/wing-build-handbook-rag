using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Domain.Targets;

namespace WingBuildHandbook.Cli.Commands;

/// <summary>
/// check-targets [--component &lt;id&gt;] — compares the catalog pinout of each component mapped in data/targets/targets.json with
/// its iNav target.h and target.c (fetched by scripts/fetch-inav-targets.ps1). Writes nothing and calls no model. Exit code 1
/// when a check is a Mismatch or a component cannot be checked.
/// </summary>
public static class CheckTargetsCommand
{
    private sealed record Mapping(string InavTag, Dictionary<string, string> Targets);

    public static Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        var i = Array.IndexOf(args, "--component");
        var only = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;

        var layout = services.GetRequiredService<DataLayout>();
        var targetsDir = Path.Combine(layout.Root, "targets");
        var mappingPath = Path.Combine(targetsDir, "targets.json");
        if (!File.Exists(mappingPath))
        {
            Console.WriteLine($"problem: {mappingPath} not found");
            return Task.FromResult(1);
        }

        var mapping = JsonSerializer.Deserialize<Mapping>(File.ReadAllText(mappingPath), new JsonSerializerOptions(JsonSerializerDefaults.Web))
                      ?? throw new InvalidDataException($"{mappingPath} is empty");
        var store = CatalogStore.Load(layout.CatalogDir);

        List<string> ids;
        if (only is null) ids = [.. mapping.Targets.Keys.Order(StringComparer.Ordinal)];
        else ids = [only];

        var problems = 0;
        var mismatches = 0;
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            var component = store.Get(id);
            if (component is null)
            {
                Console.WriteLine($"problem: {id} is not in the catalog");
                problems++;
                continue;
            }
            if (!mapping.Targets.TryGetValue(id, out var targetName))
            {
                Console.WriteLine($"problem: {id} has no iNav target in targets.json");
                problems++;
                continue;
            }

            var header = Path.Combine(targetsDir, targetName, "target.h");
            var source = Path.Combine(targetsDir, targetName, "target.c");
            if (!File.Exists(header) || !File.Exists(source))
            {
                Console.WriteLine($"problem: {id}: {targetName}/target.h or target.c is missing, run scripts/fetch-inav-targets.ps1");
                problems++;
                continue;
            }

            var target = TargetParser.Parse(targetName, File.ReadAllText(header), File.ReadAllText(source));
            var findings = TargetCrossCheck.Run(component, target);
            Console.WriteLine(TargetReportRenderer.Render(component, mapping.InavTag, target, findings));
            mismatches += findings.Count(f => f.Verdict == TargetVerdict.Mismatch);
        }

        Console.WriteLine($"mismatches: {mismatches}, problems: {problems}");
        return Task.FromResult(mismatches > 0 || problems > 0 ? 1 : 0);
    }
}
