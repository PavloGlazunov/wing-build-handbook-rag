namespace WingBuildHandbook.Domain.Catalog;

/// <summary>What a pad or pin carries. Drives the wiring planner: UART pads are paired, power pads matched by voltage.</summary>
public enum PinFunction { UartTx, UartRx, Power, Ground, Pwm, I2cSda, I2cScl, Video, Data, Other }

/// <param name="Label">The label as printed on the board, e.g. "Tx5", "4V5", "G".</param>
/// <param name="Group">Peripheral group the pad belongs to, e.g. "UART5" or "I2C"; empty when none is printed.</param>
/// <param name="VoltageV">Voltage printed for a power pad; null when not printed or selectable.</param>
/// <param name="Note">Short remark from the datasheet, e.g. "also supplied via USB"; empty when none.</param>
/// <param name="SuggestedFor">Name of the <see cref="ComponentType"/> the datasheet intends this UART for (e.g. "Gps" for the pair that firmware assigns to GPS by default); empty when it names none. Hand-set, the extractor leaves it empty.</param>
public sealed record PinoutPad(string Label, PinFunction Function, string Group = "", double? VoltageV = null, string Note = "", string SuggestedFor = "");

/// <summary>
/// Pads of one component, extracted from its datasheet transcription. <see cref="Verified"/> stays false until a
/// person has compared the pads with the datasheet: the extraction can misread small silkscreen labels, and a
/// wrong pad means a wrong solder joint.
/// </summary>
public sealed record Pinout(bool Verified, IReadOnlyList<PinoutPad> Pads);
