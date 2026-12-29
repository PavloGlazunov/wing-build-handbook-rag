namespace WingBuildHandbook.Core.Ingest.Tables;

/// <summary>
/// Finds tables that are drawn with rulings (cell borders) and reads their cells. Pure geometry: it takes lines and words, no PDF types.
/// Rulings that cross or touch form one table; their X and Y positions give the grid; two neighbouring grid cells with no ruling
/// between them are one cell (a row or column span); each word belongs to the cell holding its centre.
/// Tables with no rulings are not found (a stream heuristic would also catch pinout diagrams, which are labels on a drawing).
/// </summary>
public static class LatticeDetector
{
    /// <summary>Positions closer than this (points) are one: a border is often drawn twice, a stroke plus a thin rectangle.</summary>
    public const double Tolerance = 2;

    /// <summary>Shorter rulings are dots, corners or glyph strokes, not borders.</summary>
    public const double MinRulingLength = 3;

    /// <summary>
    /// A ruled box whose cells are mostly empty is a drawing (a wiring picture framed in boxes), not a table. Measured on the
    /// datasheets in this repo: real tables fill at least 0.87 of their cells, diagram boxes at most 0.50.
    /// </summary>
    public const double MinFilledCells = 0.6;

    /// <summary>A page with more rulings than this is a drawing or a chart: detection is quadratic in them, so the page is read as plain text.</summary>
    public const int MaxRulings = 4000;

    /// <summary>A grid with more cells than this is not a table of a datasheet (the biggest real one here has about 400).</summary>
    public const int MaxGridCells = 10000;

    private readonly record struct Seg(double At, double From, double To);

    /// <summary>The cell of a table: a block of grid cells with no ruling between them, and the words inside.</summary>
    private sealed class Region
    {
        public int MinRow = int.MaxValue, MaxRow = -1, MinCol = int.MaxValue, MaxCol = -1, Cells;
        public List<TableWord> Words { get; } = [];
        public IReadOnlyList<TextLine> Lines { get; set; } = [];
        public string Text => string.Join(' ', Lines.Select(l => l.Text));
    }

    private sealed class DisjointSet(int size)
    {
        private readonly int[] _parent = [.. Enumerable.Range(0, size)];

        public int Find(int i)
        {
            while (_parent[i] != i)
            {
                _parent[i] = _parent[_parent[i]]; // path halving: no recursion, so a long chain cannot overflow the stack
                i = _parent[i];
            }
            return i;
        }

        public void Union(int a, int b) => _parent[Find(a)] = Find(b);
    }

    public static IReadOnlyList<DetectedTable> Detect(IReadOnlyList<RulingLine> lines, IReadOnlyList<TableWord> words)
    {
        List<Seg> horizontals = [], verticals = [];
        foreach (var l in lines)
        {
            if (Math.Abs(l.Y1 - l.Y2) <= Tolerance && Math.Abs(l.X1 - l.X2) >= MinRulingLength)
                horizontals.Add(new Seg((l.Y1 + l.Y2) / 2, Math.Min(l.X1, l.X2), Math.Max(l.X1, l.X2)));
            else if (Math.Abs(l.X1 - l.X2) <= Tolerance && Math.Abs(l.Y1 - l.Y2) >= MinRulingLength)
                verticals.Add(new Seg((l.X1 + l.X2) / 2, Math.Min(l.Y1, l.Y2), Math.Max(l.Y1, l.Y2)));
        }

        if (horizontals.Count + verticals.Count > MaxRulings) return [];

        // The smallest component goes first and takes its words, so a table drawn inside another ruled box is not also read as cells of the outer one.
        List<DetectedTable> found = [];
        var free = words.ToList();
        foreach (var component in Components(horizontals, verticals).OrderBy(Area))
        {
            if (Build(component.Horizontals, component.Verticals, free) is not { } table) continue;
            found.Add(table);
            free.RemoveAll(table.Contains);
        }
        return found.OrderByDescending(t => t.Top).ToList();
    }

    private static double Area((List<Seg> Horizontals, List<Seg> Verticals) component)
    {
        var xs = component.Horizontals.SelectMany(s => new[] { s.From, s.To }).Concat(component.Verticals.Select(s => s.At)).ToList();
        var ys = component.Verticals.SelectMany(s => new[] { s.From, s.To }).Concat(component.Horizontals.Select(s => s.At)).ToList();
        return (xs.Max() - xs.Min()) * (ys.Max() - ys.Min());
    }

    private static bool Touch(Seg a, Seg b) =>
        Math.Abs(a.At - b.At) <= Tolerance && a.From <= b.To + Tolerance && b.From <= a.To + Tolerance;

    private static bool Cross(Seg horizontal, Seg vertical) =>
        horizontal.From - Tolerance <= vertical.At && vertical.At <= horizontal.To + Tolerance &&
        vertical.From - Tolerance <= horizontal.At && horizontal.At <= vertical.To + Tolerance;

    private static IEnumerable<(List<Seg> Horizontals, List<Seg> Verticals)> Components(List<Seg> hs, List<Seg> vs)
    {
        var sets = new DisjointSet(hs.Count + vs.Count);
        for (var i = 0; i < hs.Count; i++)
        {
            for (var j = i + 1; j < hs.Count; j++)
                if (Touch(hs[i], hs[j])) sets.Union(i, j);
            for (var j = 0; j < vs.Count; j++)
                if (Cross(hs[i], vs[j])) sets.Union(i, hs.Count + j);
        }
        for (var i = 0; i < vs.Count; i++)
            for (var j = i + 1; j < vs.Count; j++)
                if (Touch(vs[i], vs[j])) sets.Union(hs.Count + i, hs.Count + j);

        return Enumerable.Range(0, hs.Count + vs.Count)
            .GroupBy(sets.Find)
            .Select(g => (
                Horizontals: g.Where(i => i < hs.Count).Select(i => hs[i]).ToList(),
                Verticals: g.Where(i => i >= hs.Count).Select(i => vs[i - hs.Count]).ToList()));
    }

    private static List<double> Cluster(IEnumerable<double> values)
    {
        List<double> result = [], group = [];
        foreach (var v in values.Order())
        {
            if (group.Count > 0 && v - group[^1] > Tolerance)
            {
                result.Add(group.Average());
                group = [];
            }
            group.Add(v);
        }
        if (group.Count > 0) result.Add(group.Average());
        return result;
    }

    private static bool Covers(List<Seg> segments, double at, double along) =>
        segments.Any(s => Math.Abs(s.At - at) <= Tolerance && s.From - Tolerance <= along && along <= s.To + Tolerance);

    private static DetectedTable? Build(List<Seg> horizontals, List<Seg> verticals, IReadOnlyList<TableWord> words)
    {
        var xs = Cluster(verticals.Select(s => s.At));
        var ys = Cluster(horizontals.Select(s => s.At));
        ys.Reverse(); // top row first
        if (xs.Count < 3 || ys.Count < 3) return null; // at least two columns and two rows; one box or an underline is not a table

        int rows = ys.Count - 1, cols = xs.Count - 1;
        if (rows * cols > MaxGridCells) return null;
        var cells = new DisjointSet(rows * cols);
        for (var r = 0; r < rows; r++)
        {
            var midY = (ys[r] + ys[r + 1]) / 2;
            for (var c = 0; c < cols - 1; c++)
                if (!Covers(verticals, xs[c + 1], midY)) cells.Union((r * cols) + c, (r * cols) + c + 1);
        }
        for (var r = 0; r < rows - 1; r++)
            for (var c = 0; c < cols; c++)
                if (!Covers(horizontals, ys[r + 1], (xs[c] + xs[c + 1]) / 2)) cells.Union((r * cols) + c, ((r + 1) * cols) + c);

        Dictionary<int, Region> regions = [];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                if (!regions.TryGetValue(cells.Find((r * cols) + c), out var region)) regions[cells.Find((r * cols) + c)] = region = new Region();
                region.MinRow = Math.Min(region.MinRow, r);
                region.MaxRow = Math.Max(region.MaxRow, r);
                region.MinCol = Math.Min(region.MinCol, c);
                region.MaxCol = Math.Max(region.MaxCol, c);
                region.Cells++;
            }
        }
        // A cell merged across a missing ruling can come out L-shaped; it has no place in a grid of rows and columns, so the page stays plain text.
        if (regions.Values.Any(g => g.Cells != (g.MaxRow - g.MinRow + 1) * (g.MaxCol - g.MinCol + 1))) return null;

        double left = xs[0], right = xs[^1], top = ys[0], bottom = ys[^1];
        var any = false;
        foreach (var word in words)
        {
            if (string.IsNullOrWhiteSpace(word.Text) || word.CenterX < left || word.CenterX > right || word.CenterY < bottom || word.CenterY > top) continue;
            regions[cells.Find((RowOf(ys, word.CenterY) * cols) + ColumnOf(xs, word.CenterX))].Words.Add(word);
            any = true;
        }
        if (!any) return null;
        foreach (var region in regions.Values) region.Lines = TextLines.Group(region.Words);

        var blocks = ToBlocks(regions.Values.ToList(), rows, cols);
        return FilledShare(blocks) < MinFilledCells ? null : new DetectedTable(left, bottom, right, top, blocks);
    }

    /// <summary>Share of the cells of the grid blocks that hold text; 0 when there is no grid at all.</summary>
    private static double FilledShare(List<TableBlock> blocks)
    {
        var cells = blocks.OfType<TableGrid>().SelectMany(g => g.Rows).SelectMany(r => r).ToList();
        return cells.Count == 0 ? 0 : cells.Count(c => c.Length > 0) / (double)cells.Count;
    }

    private static int ColumnOf(List<double> xs, double x)
    {
        for (var c = 0; c < xs.Count - 2; c++)
            if (x < xs[c + 1]) return c;
        return xs.Count - 2;
    }

    private static int RowOf(List<double> ys, double y)
    {
        for (var r = 0; r < ys.Count - 2; r++)
            if (y > ys[r + 1]) return r;
        return ys.Count - 2;
    }

    private static List<TableBlock> ToBlocks(List<Region> regions, int rows, int cols)
    {
        List<TableBlock> blocks = [];
        List<IReadOnlyList<string>> grid = [];

        void Flush()
        {
            if (grid.Count > 0) blocks.Add(new TableGrid(grid));
            grid = [];
        }

        for (var r = 0; r < rows; r++)
        {
            var inRow = regions.Where(g => g.MinRow <= r && r <= g.MaxRow).OrderBy(g => g.MinCol).ToList();
            if (inRow is [{ MinCol: 0, MinRow: var from, MaxRow: var to } whole] && whole.MaxCol == cols - 1 && from == to)
            {
                // one cell over the full width: a caption or a note, not a row of the grid
                Flush();
                if (whole.Text.Length > 0) blocks.Add(new TableNote(whole.Text));
                continue;
            }
            grid.AddRange(RowsOf(inRow, cols));
        }
        Flush();
        return blocks;
    }

    /// <summary>
    /// The rows of one grid row. When two or more cells hold the same number of lines on the same baselines (S1/S2 beside PWM1/PWM2)
    /// the grid row is several table rows, and a cell with one line is repeated in each. One wrapped cell is not a split: its lines join.
    /// A cell that spans rows is repeated in every row it covers; one that spans columns sits in its first column.
    /// </summary>
    private static IEnumerable<string[]> RowsOf(List<Region> inRow, int cols)
    {
        var multiLine = inRow.Where(g => g.MinRow == g.MaxRow && g.Lines.Count > 1).ToList();
        var count = multiLine.Count == 0 ? 1 : multiLine.Max(g => g.Lines.Count);
        var widest = multiLine.Where(g => g.Lines.Count == count).ToList();
        var split = count > 1 && widest.Count >= 2 && widest.All(g => Enumerable.Range(0, count).All(i => Math.Abs(g.Lines[i].Y - widest[0].Lines[i].Y) <= Tolerance));

        for (var i = 0; i < (split ? count : 1); i++)
        {
            var row = new string[cols];
            Array.Fill(row, "");
            foreach (var g in inRow)
                row[g.MinCol] = split && g.MinRow == g.MaxRow && g.Lines.Count == count ? g.Lines[i].Text : g.Text;
            if (row.Any(cell => cell.Length > 0)) yield return row;
        }
    }
}
