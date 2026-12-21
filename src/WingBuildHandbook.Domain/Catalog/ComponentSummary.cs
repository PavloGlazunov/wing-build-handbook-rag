namespace WingBuildHandbook.Domain.Catalog;

public static class ComponentSummary
{
    /// <summary>The few specs that tell parts of one type apart, on one line, for a list of search results.</summary>
    public static string KeySpecs(Component c)
    {
        List<string> specs = [];
        if (c.UartCount is { } u) specs.Add($"{u} UART");
        if (c.CellsMin is { } min && c.CellsMax is { } max) specs.Add(min == max ? $"{min}S" : $"{min}–{max}S");
        if (c.ServoOutputs is { } s) specs.Add($"{s} servo out");
        if (c.BecOutputs.Count > 0) specs.Add("BEC " + string.Join("/", c.BecOutputs.Select(b => b.Voltage.ToInvariant("0.#") + "V")));
        if (c.VideoSystem != VideoSystem.None) specs.Add(c.VideoSystem.ToString());
        if (c.FrequencyBand is { } band) specs.Add(band.Label());
        if (c.OutputPowerMw is { } mw) specs.Add($"{mw} mW");
        if (c.Protocols.Count > 0) specs.Add(string.Join("/", c.Protocols));
        if (c.CapacityMah is { } mah) specs.Add($"{mah} mAh {c.Chemistry}");
        if (c.Kv is { } kv) specs.Add($"KV{kv}");
        if (c.MaxThrustG is { } thrust) specs.Add($"{thrust.ToInvariant("0")} g thrust");
        if (c.WingspanMm is { } span) specs.Add($"{span.ToInvariant("0")} mm span");
        if (c.WingAreaDm2 is { } area) specs.Add($"{area.ToInvariant("0.#")} dm²");
        if (c.MaxTakeoffWeightG is { } mtow) specs.Add($"MTOW {mtow.ToInvariant("0")} g");
        return string.Join(", ", specs);
    }
}
