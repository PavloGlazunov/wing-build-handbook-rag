using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Domain.Targets;
using WingBuildHandbook.Tests.Catalog;

namespace WingBuildHandbook.Tests.Targets;

/// <summary>Runs the parser and the checker on real iNav files fetched by scripts/fetch-inav-targets.ps1 (git-ignored, so the test skips without them).</summary>
public class RepoTargetTests
{
    [SkippableFact]
    public void Run_RealF405WteAgainstMatekF405Te_FindsNoUartOrTimerMismatch()
    {
        // Arrange
        var catalogDir = RepoCatalogTests.FindRepoDataDir();
        Skip.If(catalogDir is null, "running outside the repo checkout");
        var targetDir = Path.Combine(Path.GetDirectoryName(catalogDir)!, "targets", "MATEKF405TE");
        var sourcePath = Path.Combine(targetDir, "target.c");
        Skip.IfNot(File.Exists(sourcePath), "run scripts/fetch-inav-targets.ps1 first");
        var component = CatalogStore.Load(catalogDir!).Get("matek-f405-wte")!;
        var target = TargetParser.Parse("MATEKF405TE", File.ReadAllText(Path.Combine(targetDir, "target.h")), File.ReadAllText(sourcePath));

        // Act
        var findings = TargetCrossCheck.Run(component, target).ToDictionary(f => f.Check);

        // Assert
        foreach (var check in new[] { "uart.count", "uart.pads", "i2c.buses", "pwm.timers" })
            findings[check].Verdict.Should().Be(TargetVerdict.Match, findings[check].Detail);
        findings["pwm.count"].Verdict.Should().Be(TargetVerdict.Mismatch);
        findings["pwm.count"].Detail.Should().Contain("12").And.Contain("11");
    }
}
