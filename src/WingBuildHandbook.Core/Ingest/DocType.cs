namespace WingBuildHandbook.Core.Ingest;

public enum DocType
{
    Datasheet,
    Guide,
    /// <summary>Text produced by vision from an image-only datasheet page.</summary>
    Diagram,
}
