using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Catalog;

/// <summary>
/// Finds the one catalog component a question is about, so a search can be limited to that part's documents without the
/// model having to pass <c>componentId</c>. Matching is deterministic: punctuation and case are dropped, so
/// "M10Q-5883", "m10q 5883" and "M10Q5883" are the same text, and a component is named by its id, its name, either one
/// without the manufacturer word, or a model token such as "x2216". An alias has to start and end on a word boundary of the
/// text, so "dartxl" does not match inside "dartxlerator". A token that two components share ("F405") names neither; two
/// different components named in one question route to nothing, because a filter would hide one of them.
/// </summary>
public sealed class ComponentRouter
{
    /// <summary>Shorter squeezed aliases ("rp3", "dart") are too easy to hit by accident.</summary>
    private const int MinAliasLength = 4;

    private readonly List<(string Alias, string Id)> _aliases;
    private readonly HashSet<string> _nameForms;

    public ComponentRouter(IEnumerable<Component> components)
    {
        components = [.. components];
        _nameForms = [with(StringComparer.Ordinal), .. components.SelectMany(NameFormsOf).Where(f => f.Length > 0)];
        Dictionary<string, HashSet<string>> byAlias = [with(StringComparer.Ordinal)];
        foreach (var component in components)
            foreach (var alias in AliasesOf(component))
            {
                if (!byAlias.TryGetValue(alias, out var ids)) byAlias[alias] = ids = [with(StringComparer.OrdinalIgnoreCase)];
                ids.Add(component.Id);
            }

        // Only an alias that names a single component can route; a shared one ("f405") is dropped here.
        _aliases = byAlias.Where(a => a.Value.Count == 1).Select(a => (a.Key, a.Value.Single())).ToList();
    }

    /// <summary>
    /// The id of the single component the texts name, or null when they name none or several. Each text is matched on its own, so
    /// the end of one and the start of the next never spell an alias together (the user's wording and its English rewrite).
    /// </summary>
    public string? Route(params string[] texts)
    {
        var named = NamedIds(texts);
        return named.Count == 1 ? named[0] : null;
    }

    /// <summary>
    /// Every component the texts name, each once, in the order they are written (text by text). <see cref="Route"/> uses it for one part; the coverage check
    /// of <c>search_docs</c> uses all of them to see which named part no result belongs to.
    /// </summary>
    public IReadOnlyList<string> NamedIds(params string[] texts)
    {
        HashSet<string> seen = [with(StringComparer.OrdinalIgnoreCase)];
        List<string> named = [];
        foreach (var text in texts)
            foreach (var id in Named(text))
                if (seen.Add(id)) named.Add(id);
        return named;
    }

    private List<string> Named(string text)
    {
        var tokens = Tokens(text);
        var squeezed = string.Concat(tokens);

        // Offsets in the squeezed text where a word starts or ends.
        HashSet<int> boundaries = [0];
        var offset = 0;
        foreach (var token in tokens) boundaries.Add(offset += token.Length);

        List<(int Start, int End, string Id)> hits = [];
        foreach (var (alias, id) in _aliases)
            for (var at = squeezed.IndexOf(alias, StringComparison.Ordinal); at >= 0; at = squeezed.IndexOf(alias, at + 1, StringComparison.Ordinal))
                if (boundaries.Contains(at) && boundaries.Contains(at + alias.Length)) hits.Add((at, at + alias.Length, id));

        // "f405wtev2" contains "f405wte": when another component's longer alias covers a match, the user named the longer one.
        return hits
            .Where(h => !hits.Any(o => o.Id != h.Id && o.End - o.Start > h.End - h.Start && o.Start <= h.Start && o.End >= h.End))
            .OrderBy(h => h.Start)
            .Select(h => h.Id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// True when the token spells a component's id or name, with or without the manufacturer word ("F405-WTE", "M10Q-5883"), shared or not. A model
    /// token ("x2216", "tx3000ac") is not a name: it says which part, and it is the same kind of text as a part number.
    /// </summary>
    public bool IsName(string token) => _nameForms.Contains(string.Concat(Tokens(token)));

    /// <summary>Full forms and the forms without the leading manufacturer word ("matek-f405-wte" -> "f405wte").</summary>
    private static IEnumerable<string> NameFormsOf(Component component)
    {
        var idTokens = Tokens(component.Id);
        var nameTokens = Tokens(component.Name);

        yield return string.Concat(idTokens);
        yield return string.Concat(nameTokens);
        if (idTokens.Count > 1) yield return string.Concat(idTokens.Skip(1));
        if (nameTokens.Count > 1) yield return string.Concat(nameTokens.Skip(1));
    }

    private static IEnumerable<string> AliasesOf(Component component)
    {
        HashSet<string> aliases = [with(StringComparer.Ordinal)];
        var idTokens = Tokens(component.Id);
        var nameTokens = Tokens(component.Name);

        aliases.UnionWith(NameFormsOf(component));

        // Model tokens: a letter first, then a digit ("x2216", "at2814", "h743"). A token that opens with a digit is a quantity
        // ("915mhz", "4ghz" from 2.4GHz, "880kv", "4s2p"), which says what a part is rated for, not which part it is.
        foreach (var token in idTokens.Concat(nameTokens))
            if (char.IsAsciiLetter(token[0]) && token.Any(char.IsAsciiDigit)) aliases.Add(token);

        return aliases.Where(a => a.Length >= MinAliasLength);
    }

    /// <summary>Lowercase alphanumeric runs: "F405-WTE" is "f405" and "wte".</summary>
    private static List<string> Tokens(string text)
    {
        List<string> tokens = [];
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isAlphanumeric = i < text.Length && char.IsAsciiLetterOrDigit(text[i]);
            if (isAlphanumeric && start < 0) start = i;
            else if (!isAlphanumeric && start >= 0)
            {
                tokens.Add(text[start..i].ToLowerInvariant());
                start = -1;
            }
        }
        return tokens;
    }
}
