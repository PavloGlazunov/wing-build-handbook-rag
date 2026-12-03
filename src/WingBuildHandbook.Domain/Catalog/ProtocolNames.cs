namespace WingBuildHandbook.Domain.Catalog;

/// <summary>
/// Compares protocol names the way datasheets spell them: case, spaces, dots and dashes are ignored
/// ("S.BUS" = "SBUS", "Smart Audio" = "SmartAudio"), and true synonyms map to one name ("UBX" = "UBLOX").
/// </summary>
public static class ProtocolNames
{
    private static readonly Dictionary<string, string> Synonyms = new()
    {
        ["UBX"] = "UBLOX",
        ["CROSSFIRE"] = "CRSF",
        ["EXPRESSLRS"] = "ELRS",
        ["IRCTRAMP"] = "TRAMP",
    };

    public static string Key(string protocol)
    {
        var key = new string(protocol.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return Synonyms.GetValueOrDefault(key, key);
    }

    public static bool Same(string a, string b) => Key(a) == Key(b);
}
