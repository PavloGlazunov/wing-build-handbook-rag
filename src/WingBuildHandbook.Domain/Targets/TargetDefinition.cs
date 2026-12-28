namespace WingBuildHandbook.Domain.Targets;

/// <summary>One <c>DEF_TIM</c> entry of a target's <c>target.c</c>.</summary>
/// <param name="Timer">Timer, e.g. <c>TIM8</c>.</param>
/// <param name="Channel">Channel, e.g. <c>CH4</c> or <c>CH3N</c>.</param>
/// <param name="Use">The <c>TIM_USE_*</c> token.</param>
/// <param name="Label">First <c>S&lt;digits&gt;</c> token of the trailing comment, else null.</param>
public sealed record TimerOutput(string Timer, string Channel, string Use, string? Label);

/// <summary>An iNav target as the pieces of <c>target.h</c> and <c>target.c</c> the pinout cross-check needs.</summary>
/// <param name="Name">Target folder name, e.g. <c>MATEKF405</c>.</param>
/// <param name="Uarts">Numbers of every <c>USE_UARTn</c> define.</param>
/// <param name="I2cBuses">Numbers of every <c>USE_I2C_DEVICE_n</c> define.</param>
/// <param name="Timers">Every active <c>DEF_TIM</c> line.</param>
/// <param name="MaxPwmOutputPorts"><c>MAX_PWM_OUTPUT_PORTS</c> when stated.</param>
/// <param name="HasConditionals">The header or the source uses <c>#if</c>, <c>#ifdef</c> or <c>#ifndef</c>, so the sets and timers are a union over branches.</param>
public sealed record TargetDefinition(
    string Name,
    IReadOnlySet<int> Uarts,
    IReadOnlySet<int> I2cBuses,
    IReadOnlyList<TimerOutput> Timers,
    int? MaxPwmOutputPorts,
    bool HasConditionals);
