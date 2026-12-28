using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace WingBuildHandbook.Core.Ingest.Tables;

/// <summary>
/// The rulings of a PDF page: what <see cref="LatticeDetector"/> takes as table borders. Datasheet tools draw a border either as a
/// stroked line (a rectangle's four edges included) or as a filled rectangle a fraction of a point thick, so both are read.
/// A filled shape that is not thin is a shaded background, not a border, and is left out; so are clipping paths, which draw nothing.
/// </summary>
public static class PdfRulings
{
    public static IReadOnlyList<RulingLine> Extract(Page page)
    {
        List<RulingLine> rulings = [];
        foreach (var path in page.Paths)
        {
            foreach (var subpath in path)
            {
                if (path.IsStroked) rulings.AddRange(Edges(subpath));
                if (path.IsFilled && ThinRectangle(subpath) is { } ruling) rulings.Add(ruling);
            }
        }
        return rulings;
    }

    private static IEnumerable<RulingLine> Edges(PdfSubpath subpath)
    {
        PdfPoint? start = null, last = null;
        foreach (var command in subpath.Commands)
        {
            switch (command)
            {
                case PdfSubpath.Move move:
                    start = last = move.Location;
                    break;
                case PdfSubpath.Line line:
                    yield return new RulingLine(line.From.X, line.From.Y, line.To.X, line.To.Y);
                    last = line.To;
                    break;
                case PdfSubpath.Close when start is { } from && last is { } to:
                    yield return new RulingLine(to.X, to.Y, from.X, from.Y);
                    break;
            }
        }
    }

    /// <summary>The centre line of a filled shape that is a long, thin bar; null for anything else.</summary>
    private static RulingLine? ThinRectangle(PdfSubpath subpath)
    {
        if (subpath.GetBoundingRectangle() is not { } box) return null;
        if (box.Width <= LatticeDetector.Tolerance && box.Height >= LatticeDetector.MinRulingLength)
            return new RulingLine(box.Left + (box.Width / 2), box.Bottom, box.Left + (box.Width / 2), box.Top);
        if (box.Height <= LatticeDetector.Tolerance && box.Width >= LatticeDetector.MinRulingLength)
            return new RulingLine(box.Left, box.Bottom + (box.Height / 2), box.Right, box.Bottom + (box.Height / 2));
        return null;
    }
}
