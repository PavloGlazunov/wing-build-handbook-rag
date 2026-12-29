using FluentAssertions;
using WingBuildHandbook.Core.Ingest.Tables;

namespace WingBuildHandbook.Tests.Ingest;

public class LatticeDetectorTests
{
    /// <summary>A full grid: every horizontal and vertical line runs the whole table.</summary>
    private static List<RulingLine> Grid(double[] xs, double[] ys) =>
    [
        .. ys.Select(y => new RulingLine(xs[0], y, xs[^1], y)),
        .. xs.Select(x => new RulingLine(x, ys[^1], x, ys[0])),
    ];

    private static TableWord Word(string text, double left, double bottom) => new(text, left, bottom, left + (6 * text.Length), bottom + 10);

    /// <summary>Every grid row of the table as "cell | cell".</summary>
    private static IReadOnlyList<string> RowsOf(DetectedTable table) => table.Blocks.OfType<TableGrid>().SelectMany(Join).ToList();

    private static IEnumerable<string> Join(TableGrid grid) => grid.Rows.Select(r => string.Join(" | ", r));

    [Fact]
    public void Detect_TwoByTwoGrid_ReturnsHeaderAndRow()
    {
        // Arrange
        var lines = Grid([100, 200, 300], [300, 260, 220]);
        TableWord[] words = [Word("Pad", 105, 270), Word("Pin", 205, 270), Word("S1", 105, 230), Word("PA8", 205, 230)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        var table = tables.Should().ContainSingle().Subject;
        table.Blocks.Should().ContainSingle().Which.Should().BeOfType<TableGrid>();
        RowsOf(table).Should().Equal("Pad | Pin", "S1 | PA8");
        (table.Left, table.Right, table.Top, table.Bottom).Should().Be((100d, 300d, 300d, 220d));
    }

    [Fact]
    public void Detect_CellWithTwoWords_JoinsThemWithSpace()
    {
        // Arrange
        var lines = Grid([100, 200, 300], [300, 260, 220]);
        TableWord[] words = [Word("A", 105, 270), Word("B", 205, 270), Word("NO", 105, 230), Word("DMA", 130, 230), Word("x", 205, 230)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        RowsOf(tables.Single())[1].Should().Be("NO DMA | x");
    }

    [Fact]
    public void Detect_LinesDrawnTwiceWithTinyOffset_GivesTheSameTable()
    {
        // Arrange
        List<RulingLine> lines = [.. Grid([100, 200, 300], [300, 260, 220]), .. Grid([100.2, 200.2, 300.2], [300.2, 260.2, 220.2])];
        TableWord[] words = [Word("Pad", 105, 270), Word("Pin", 205, 270), Word("S1", 105, 230), Word("PA8", 205, 230)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        RowsOf(tables.Single()).Should().Equal("Pad | Pin", "S1 | PA8");
    }

    [Fact]
    public void Detect_NoRuleBetweenRowsOfOneColumn_RepeatsTheValueInEachRow()
    {
        // Arrange: the left column is one cell over three rows ("Grp"), the right column has a rule between its rows.
        double[] xs = [100, 200, 300];
        List<RulingLine> lines =
        [
            new(100, 300, 300, 300), new(100, 180, 300, 180),
            new(200, 260, 300, 260), new(200, 220, 300, 220),
            .. xs.Select(x => new RulingLine(x, 180, x, 300)),
        ];
        TableWord[] words = [Word("Grp", 105, 230), Word("H", 205, 270), Word("a", 205, 230), Word("b", 205, 190)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        RowsOf(tables.Single()).Should().Equal("Grp | H", "Grp | a", "Grp | b");
    }

    [Fact]
    public void Detect_RowWithoutVerticalDivider_BecomesNoteAndSplitsTheGrid()
    {
        // Arrange: the third row has no rule at x=200, so it is one cell over the full width.
        double[] ys = [300, 260, 220, 180, 140];
        List<RulingLine> lines =
        [
            .. ys.Select(y => new RulingLine(100, y, 300, y)),
            new(100, 140, 100, 300), new(300, 140, 300, 300),
            new(200, 220, 200, 300), new(200, 140, 200, 180),
        ];
        TableWord[] words =
        [
            Word("A1", 105, 270), Word("B1", 205, 270), Word("A2", 105, 230), Word("B2", 205, 230),
            Word("Mixing", 105, 190), Word("DShot", 160, 190), Word("A4", 105, 150), Word("B4", 205, 150),
        ];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        var blocks = tables.Should().ContainSingle().Subject.Blocks;
        blocks.Should().HaveCount(3);
        Join((TableGrid)blocks[0]).Should().Equal("A1 | B1", "A2 | B2");
        blocks[1].Should().Be(new TableNote("Mixing DShot"));
        Join((TableGrid)blocks[2]).Should().Equal("A4 | B4");
    }

    [Fact]
    public void Detect_TwoColumnsWithAlignedLines_SplitsTheRowAndRepeatsTheSingleLineCell()
    {
        // Arrange: one tall row; S1/S2 and PWM1/PWM2 sit on the same two baselines, "Group1" is a single line.
        var lines = Grid([100, 200, 300, 400], [300, 270, 222]);
        TableWord[] words =
        [
            Word("Pad", 105, 280), Word("Out", 205, 280), Word("Grp", 305, 280),
            Word("S1", 105, 250), Word("S2", 105, 235),
            Word("PWM1", 205, 250), Word("PWM2", 205, 235),
            Word("Group1", 305, 242),
        ];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        RowsOf(tables.Single()).Should().Equal("Pad | Out | Grp", "S1 | PWM1 | Group1", "S2 | PWM2 | Group1");
    }

    [Fact]
    public void Detect_OnlyOneCellWithWrappedLines_JoinsLinesInsteadOfSplittingTheRow()
    {
        // Arrange
        var lines = Grid([100, 200, 300], [300, 270, 222]);
        TableWord[] words = [Word("A", 105, 280), Word("B", 205, 280), Word("x", 105, 242), Word("long", 205, 250), Word("text", 205, 235)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        RowsOf(tables.Single()).Should().Equal("A | B", "x | long text");
    }

    [Fact]
    public void Detect_WordOutsideTheGrid_IsNotInTheTable()
    {
        // Arrange
        var lines = Grid([100, 200, 300], [300, 260, 220]);
        var outside = Word("Title", 105, 320);
        TableWord[] words = [outside, Word("A", 105, 270), Word("B", 205, 270), Word("C", 105, 230), Word("D", 205, 230)];

        // Act
        var table = LatticeDetector.Detect(lines, words).Single();

        // Assert
        table.Contains(outside).Should().BeFalse();
        table.Contains(words[1]).Should().BeTrue();
        table.ToMarkdown().Should().NotContain("Title");
    }

    [Fact]
    public void Detect_GridThatIsMostlyEmpty_IsADrawingNotATable()
    {
        // Arrange: nine cells, one label; a ruled diagram box, as around a wiring picture.
        var lines = Grid([100, 200, 300, 400], [300, 260, 220, 180]);
        TableWord[] words = [Word("Camera-1", 205, 270)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        tables.Should().BeEmpty();
    }

    [Fact]
    public void Detect_GridWithAFewEmptyCells_IsStillATable()
    {
        // Arrange: seven of nine cells filled
        var lines = Grid([100, 200, 300, 400], [300, 260, 220, 180]);
        TableWord[] words =
        [
            Word("A", 105, 270), Word("B", 205, 270), Word("C", 305, 270),
            Word("D", 105, 230), Word("E", 205, 230),
            Word("F", 105, 190), Word("G", 205, 190),
        ];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        RowsOf(tables.Should().ContainSingle().Subject).Should().Equal("A | B | C", "D | E | ", "F | G | ");
    }

    [Fact]
    public void Detect_SingleUnderline_ReturnsNoTable()
    {
        // Arrange
        List<RulingLine> lines = [new(100, 300, 300, 300)];
        TableWord[] words = [Word("Heading", 105, 305)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        tables.Should().BeEmpty();
    }

    [Fact]
    public void Detect_BoxWithoutInnerLines_ReturnsNoTable()
    {
        // Arrange
        var lines = Grid([100, 300], [300, 220]);
        TableWord[] words = [Word("Framed text", 105, 250)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        tables.Should().BeEmpty();
    }

    [Fact]
    public void Detect_TwoSeparateGrids_ReturnsTwoTables()
    {
        // Arrange
        List<RulingLine> lines = [.. Grid([100, 200, 300], [700, 660, 620]), .. Grid([100, 200, 300], [300, 260, 220])];
        TableWord[] words =
        [
            Word("A", 105, 670), Word("B", 205, 670), Word("C", 105, 630), Word("D", 205, 630),
            Word("E", 105, 270), Word("F", 205, 270), Word("G", 105, 230), Word("H", 205, 230),
        ];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        tables.Should().HaveCount(2);
        RowsOf(tables.Single(t => t.Top > 500))[0].Should().Be("A | B");
        RowsOf(tables.Single(t => t.Top < 500))[0].Should().Be("E | F");
    }

    [Fact]
    public void Detect_NoWordsInTheGrid_ReturnsNoTable()
    {
        // Arrange
        var lines = Grid([100, 200, 300], [300, 260, 220]);

        // Act
        var tables = LatticeDetector.Detect(lines, []);

        // Assert
        tables.Should().BeEmpty();
    }

    [Fact]
    public void Detect_MergedCellThatIsNotARectangle_ReturnsNoTable()
    {
        // Arrange: the border under B and the border between A and B are missing, so A, B and C join in an L; D stays alone.
        // A third column with a full grid keeps the table above the filled-cells threshold, so only the L can reject it.
        List<RulingLine> lines =
        [
            new(100, 300, 400, 300), new(100, 220, 400, 220), new(100, 300, 100, 220), new(300, 300, 300, 220), new(400, 300, 400, 220),
            new(200, 260, 200, 220), // the middle vertical covers the lower row only
            new(100, 260, 200, 260), // the middle horizontal covers the left column only
            new(300, 260, 400, 260),
        ];
        TableWord[] words = [Word("A", 105, 270), Word("B", 205, 270), Word("C", 205, 230), Word("D", 105, 230), Word("E", 305, 270), Word("F", 305, 230)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        tables.Should().BeEmpty("an L-shaped cell cannot be written as a grid cell without losing or repeating text");
    }

    [Fact]
    public void Detect_TableInsideAnotherRuledBox_GivesEachWordToTheInnerTableOnly()
    {
        // Arrange: a 2x2 table in the top-right cell of a bigger grid; the two share no ruling
        var lines = Grid([0, 200, 400], [400, 200, 0]);
        lines.AddRange(Grid([220, 260, 300], [380, 340, 300]));
        TableWord[] words =
        [
            Word("O1", 10, 300), Word("O2", 10, 100), Word("O3", 210, 100),
            Word("H1", 225, 350), Word("H2", 265, 350), Word("S1", 225, 310), Word("PA8", 265, 310),
        ];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        tables.Should().HaveCount(2);
        var text = string.Join('\n', tables.Select(t => t.ToMarkdown()));
        text.Split("PA8").Should().HaveCount(2, "a word belongs to one table");
        RowsOf(tables.Single(t => t.Right < 350)).Should().Equal("H1 | H2", "S1 | PA8");
    }

    [Fact]
    public void Detect_MoreRulingsThanTheCap_SkipsThePage()
    {
        // Arrange: a real table among thousands of drawing strokes (a hatched chart)
        var lines = Grid([100, 200, 300], [300, 260, 220]);
        lines.AddRange(Enumerable.Range(0, LatticeDetector.MaxRulings).Select(i => new RulingLine(1000, 1000 + (i * 5), 1100, 1000 + (i * 5))));
        TableWord[] words = [Word("Pad", 105, 270), Word("Pin", 205, 270), Word("S1", 105, 230), Word("PA8", 205, 230)];

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        tables.Should().BeEmpty();
    }

    [Fact]
    public void Detect_GridWithMoreCellsThanTheCap_ReturnsNoTable()
    {
        // Arrange: a page-size grid of tiny cells, every one with a word
        var steps = Enumerable.Range(0, 111).Select(i => i * 10d).ToArray();
        var lines = Grid(steps, [.. steps.Reverse()]);
        var words = steps.SkipLast(1).SelectMany(x => steps.SkipLast(1).Select(y => Word("x", x + 1, y + 1))).ToList();

        // Act
        var tables = LatticeDetector.Detect(lines, words);

        // Assert
        tables.Should().BeEmpty();
    }
}
