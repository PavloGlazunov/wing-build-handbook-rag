using System.Globalization;
using System.Text.RegularExpressions;

namespace WingBuildHandbook.Domain.Targets;

/// <summary>
/// Reads the few facts the pinout cross-check needs out of an iNav <c>target.h</c> and <c>target.c</c>. Every line is
/// matched on its own and the preprocessor is not evaluated, so the branches of an <c>#if</c> are united.
/// </summary>
public static partial class TargetParser
{
    public static TargetDefinition Parse(string name, string header, string source)
    {
        HashSet<int> uarts = [];
        HashSet<int> i2c = [];
        int? maxPwm = null;
        var conditionals = false;

        foreach (var line in Lines(header))
        {
            if (UartRegex().Match(line) is { Success: true } uart) uarts.Add(Number(uart));
            else if (I2cRegex().Match(line) is { Success: true } bus) i2c.Add(Number(bus));
            else if (MaxPwmRegex().Match(line) is { Success: true } pwm) maxPwm = Number(pwm);
            else if (ConditionalRegex().IsMatch(line)) conditionals = true;
        }

        List<TimerOutput> timers = [];
        foreach (var line in Lines(source))
        {
            if (ConditionalRegex().IsMatch(line)) conditionals = true;
            if (DefTimRegex().Match(line) is not { Success: true } tim) continue;

            var label = LabelRegex().Match(line[tim.Length..]) is { Success: true } l ? l.Groups[1].Value : null;
            timers.Add(new TimerOutput(tim.Groups[1].Value, tim.Groups[2].Value, tim.Groups[3].Value, label));
        }

        return new TargetDefinition(name, uarts, i2c, timers, maxPwm, conditionals);
    }

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.TrimEntries);

    private static int Number(Match m) => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\s*#\s*define\s+USE_UART(\d+)\b")]
    private static partial Regex UartRegex();

    [GeneratedRegex(@"^\s*#\s*define\s+USE_I2C_DEVICE_(\d+)\b")]
    private static partial Regex I2cRegex();

    [GeneratedRegex(@"^\s*#\s*define\s+MAX_PWM_OUTPUT_PORTS\s+(\d+)")]
    private static partial Regex MaxPwmRegex();

    [GeneratedRegex(@"^\s*#\s*(?:if|ifdef|ifndef)\b")]
    private static partial Regex ConditionalRegex();

    [GeneratedRegex(@"^\s*DEF_TIM\(\s*(TIM\d+)\s*,\s*(CH\d+N?)\s*,\s*\w+\s*,\s*(TIM_USE_\w+)")]
    private static partial Regex DefTimRegex();

    [GeneratedRegex(@"//\s*(S\d+)\b")]
    private static partial Regex LabelRegex();
}
