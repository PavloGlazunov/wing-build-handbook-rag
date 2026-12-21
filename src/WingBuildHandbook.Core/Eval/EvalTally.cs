namespace WingBuildHandbook.Core.Eval;

/// <summary>
/// The score of one eval run. A case that threw (<see cref="Errors"/>) counts as attempted and not passed, so a flaky model or
/// service cannot raise the percentage; only a case that was never tried (a replay without a cassette) is left out.
/// </summary>
public sealed class EvalTally
{
    public int Passed { get; private set; }

    public int Failed { get; private set; }

    public int Errors { get; private set; }

    public int Skipped { get; private set; }

    public int Attempted => Passed + Failed + Errors;

    public int Percent => Attempted == 0 ? 0 : Passed * 100 / Attempted;

    /// <summary>1 when a case could not be run at all; a wrong answer alone is a result, not a failure of the run.</summary>
    public int ExitCode => Errors > 0 ? 1 : 0;

    public void Scored(bool pass)
    {
        if (pass) Passed++;
        else Failed++;
    }

    public void Error() => Errors++;

    public void Skip() => Skipped++;

    public string Summary() =>
        $"{Passed}/{Attempted} passed ({Percent} %)"
        + (Errors > 0 ? $", {Errors} error(s) counted as not passed" : "")
        + (Skipped > 0 ? $", {Skipped} skipped" : "");
}
