using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Domain.Targets;
using WingBuildHandbook.Tests.Catalog;

namespace WingBuildHandbook.Tests.Targets;

/// <summary>Runs the parser and the checker on real iNav files fetched by scripts/fetch-inav-targets.ps1 (git-ignored, so the test skips without them).</summary>
public class RepoTargetTests
{
    [SkippableFact]
    public void Run_RealF405WteAgainstMatekF405Te_AllFiveChecksMatch()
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
        findings.Keys.Should().BeEquivalentTo("uart.count", "uart.pads", "i2c.buses", "pwm.timers", "pwm.count");
        foreach (var finding in findings.Values)
            finding.Verdict.Should().Be(TargetVerdict.Match, finding.Detail);
        findings["pwm.count"].Detail.Should().Contain("11 S pads").And.Contain("11 S outputs")
            .And.Contain("servoOutputs 12").And.Contain("MAX_PWM_OUTPUT_PORTS 11");
    }
}
