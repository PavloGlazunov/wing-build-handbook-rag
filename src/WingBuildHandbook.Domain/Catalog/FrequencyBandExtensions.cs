namespace WingBuildHandbook.Domain.Catalog;

public static class FrequencyBandExtensions
{
    /// <summary>Band as people write it: 900MHz, 2.4GHz, 5.8GHz, 1.3GHz.</summary>
    public static string Label(this FrequencyBand band) => band.ToString().Replace("Band", "").Replace('_', '.');
}
