using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Cli.Commands;

/// <summary>
/// extract-pinouts [--component &lt;id&gt;] [--force] — adds a pinout section to catalog files from the cached vision
/// transcriptions of the datasheets. One Claude call per component that has no pinout yet; no vision calls.
/// </summary>
public static class ExtractPinoutsCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        var i = Array.IndexOf(args, "--component");
        var component = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var force = args.Contains("--force");

        Console.WriteLine($"Extracting pinouts{(component is null ? "" : $" for {component}")} (one Claude call per component without a pinout) ...");
        var summary = await services.GetRequiredService<PinoutPipeline>().RunAsync(component, force, ct);

        Console.WriteLine($"written: {summary.Written}");
        Console.WriteLine($"kept:    {summary.Skipped} (already have a pinout)");
        foreach (var problem in summary.Problems) Console.WriteLine($"problem: {problem}");
        if (summary.Written > 0)
            Console.WriteLine("Compare the pads with the datasheets, then set \"verified\": true in each catalog file's pinout.");
        return summary.Problems.Count > 0 ? 1 : 0;
    }
}
