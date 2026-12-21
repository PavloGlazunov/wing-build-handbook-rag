using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Tests.Ingest;

namespace WingBuildHandbook.Tests.Agent;

public class UploadedDatasheetReaderTests : IDisposable
{
    private const string StackJson = """
        {"components":[
          {"id":"","name":"Galychyna F405 FC","type":"FlightController","uartCount":5,"servoOutputs":null,"motorOutputs":8,"features":["iNav"]},
          {"id":"","name":"Galychyna 4in1 60A ESC","type":"Esc","maxCurrentA":60}
        ]}
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("fpv-upload").FullName;
    private readonly List<string> _extractedText = [];
    private int _visionCalls;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private UploadedDatasheetReader Reader() => new(
        new SpecExtractor((_, user, _, _) => { _extractedText.Add(user); return Task.FromResult(StackJson); }),
        new DiagramDescriber(Path.Combine(_dir, "cache"), (_, _) => { _visionCalls++; return Task.FromResult("Pads: M1 M2 M3 M4 5V GND"); }));

    private string Pdf(params string[] pages)
    {
        var path = Path.Combine(_dir, "stack.pdf");
        File.WriteAllBytes(path, DocumentLoaderTests.BuildPdf(pages));
        return path;
    }

    [Fact]
    public async Task ReadAsync_TextAndImagePages_DescribesImagesAndExtractsEveryComponent()
    {
        // Arrange
        var text = "Flight controller F405, 5 UARTs, iNav target, BEC 5V 2A, input 3-6S LiPo";

        // Act
        var sheet = await Reader().ReadAsync(Pdf(text, "x"), "galychyna.pdf", null, CancellationToken.None);

        // Assert
        _visionCalls.Should().Be(1, "the second page has almost no text");
        sheet.Pages.Select(p => p.DocType).Should().Equal(DocType.Datasheet, DocType.Diagram);
        sheet.Pages.Should().OnlyContain(p => p.Source == "galychyna.pdf");
        _extractedText.Should().ContainSingle().Which.Should().Contain("5 UARTs").And.Contain("Pads: M1");

        sheet.Components.Select(c => c.Id).Should().Equal("upload-galychyna-f405-fc-flightcontroller", "upload-galychyna-4in1-60a-esc-esc");
        sheet.Components.Should().OnlyContain(c => c.SourceFile == "galychyna.pdf");
        sheet.Components[0].MotorOutputs.Should().Be(8);
    }

    [Fact]
    public async Task ReadAsync_MoreThanMaxPages_ThrowsInvalidDataExceptionBeforeAnyPaidCall()
    {
        // Arrange
        var pages = Enumerable.Range(1, UploadedDatasheetReader.MaxPages + 1).Select(i => $"page {i} with enough text to not be a diagram page at all").ToArray();

        // Act
        var act = () => Reader().ReadAsync(Pdf(pages), "big.pdf", null, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*at most*");
        _visionCalls.Should().Be(0);
        _extractedText.Should().BeEmpty();
    }

    [Fact]
    public async Task ReadAsync_FileThatIsNotPdf_ThrowsInvalidDataExceptionWithPlainMessage()
    {
        // Arrange
        var path = Path.Combine(_dir, "fake.pdf");
        File.WriteAllText(path, "this is not a pdf");

        // Act
        var act = () => Reader().ReadAsync(path, "fake.pdf", null, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*not a readable PDF*");
        _extractedText.Should().BeEmpty();
    }
}
