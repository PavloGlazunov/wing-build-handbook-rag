using FluentAssertions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;
using WingBuildHandbook.Core.Ingest.Tables;

namespace WingBuildHandbook.Tests.Ingest;

public class PdfRulingsTests
{
    private static IReadOnlyList<RulingLine> Rulings(Action<PdfPageBuilder> draw)
    {
        var builder = new PdfDocumentBuilder();
        draw(builder.AddPage(PageSize.A4));
        using var pdf = PdfDocument.Open(builder.Build());
        return PdfRulings.Extract(pdf.GetPage(1));
    }

    [Fact]
    public void Extract_StrokedLine_ReturnsItAsOneRuling()
    {
        // Arrange + Act
        var rulings = Rulings(p => p.DrawLine(new PdfPoint(50, 700), new PdfPoint(350, 700), 0.5));

        // Assert
        rulings.Should().ContainSingle().Which.Should().Be(new RulingLine(50, 700, 350, 700));
    }

    [Fact]
    public void Extract_StrokedRectangle_ReturnsAllFourEdges()
    {
        // Arrange + Act
        var rulings = Rulings(p => p.DrawRectangle(new PdfPoint(100, 600), 200, 50, 1));

        // Assert: the closing edge counts too
        rulings.Count(r => r.Y1 == r.Y2 && r.Y1 == 600 && Math.Abs(r.X1 - r.X2) == 200).Should().Be(1);
        rulings.Count(r => r.Y1 == r.Y2 && r.Y1 == 650 && Math.Abs(r.X1 - r.X2) == 200).Should().Be(1);
        rulings.Count(r => r.X1 == r.X2 && r.X1 == 100 && Math.Abs(r.Y1 - r.Y2) == 50).Should().Be(1);
        rulings.Count(r => r.X1 == r.X2 && r.X1 == 300 && Math.Abs(r.Y1 - r.Y2) == 50).Should().Be(1);
    }

    [Fact]
    public void Extract_FilledHairlineBar_ReturnsItsCentreLine()
    {
        // Arrange + Act
        var rulings = Rulings(p => p.DrawRectangle(new PdfPoint(100, 600), 200, 0.5, 0, fill: true));

        // Assert
        rulings.Should().Contain(new RulingLine(100, 600.25, 300, 600.25));
    }

    [Fact]
    public void Extract_FilledBlock_IsNotARuling()
    {
        // Arrange + Act: a shaded cell background, 100 x 100
        var rulings = Rulings(p => p.DrawRectangle(new PdfPoint(100, 600), 100, 100, 0, fill: true));

        // Assert
        rulings.Should().NotContain(r => r.Y1 == r.Y2 && r.Y1 > 600 && r.Y1 < 700, "only a thin filled bar is a border");
        rulings.Should().NotContain(r => r.X1 == r.X2 && r.X1 > 100 && r.X1 < 200);
    }

    [Fact]
    public void Extract_PageWithoutGraphics_ReturnsNothing()
    {
        // Arrange + Act
        var rulings = Rulings(_ => { });

        // Assert
        rulings.Should().BeEmpty();
    }
}
