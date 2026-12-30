using FluentAssertions;
using WingBuildHandbook.Core.Eval;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.VectorStore;

public class PartNumberDetectorTests
{
    [Theory]
    [InlineData("SAM-M10Q-00B default baud rate")]
    [InlineData("Стабілізатор ME6206 3.3V і конденсатор")]
    [InlineData("Проводка TX3000AC: вхід 14-28 В")]
    [InlineData("Яке значення fw_iterm_throw_limit за замовчуванням?")]
    [InlineData("Контакти ERx і ETx від ESP8285")]
    [InlineData("DLVR-L10D digital airspeed sensor")]
    [InlineData("Роз'єм SM06B-GHS-TB на GPS-модулі")]
    [InlineData("ICM42688-P IMU with SPL06-001 barometer")]
    [InlineData("NTF_LED_TYPES with SERVO12_FUNCTION 120")]
    [InlineData("MAX-M10S has no built-in flash")]
    public void Matches_QueryNamingAnIdentifier_IsTrue(string query) =>
        PartNumberDetector.Matches(query).Should().BeTrue();

    [Theory]
    [InlineData("Which UART do I wire TX5 to on the F405?")]
    [InlineData("Яке живлення 4V5 і 5V дає плата?")]
    [InlineData("What is the 2.4 GHz band for?")]
    [InlineData("Модифікація приймача на 433 МГц")]
    [InlineData("Як підключити UART1 до GPS?")]
    [InlineData("Чому стабілізатор монтують під кутом?")]
    [InlineData("How do I set the M10Q baud rate?")]
    [InlineData("RTH and a_b mixed")]
    [InlineData("")]
    public void Matches_PlainQuestionOrShortPadName_IsFalse(string query) =>
        PartNumberDetector.Matches(query).Should().BeFalse();

    [Theory]
    [InlineData("Which UART is the GPS on, on the Matek F405-WTE?")]
    [InlineData("Яка напруга живлення у Matek M10Q-5883?")]
    public void Matches_ComponentNameFromTheCatalog_IsFalse(string query)
    {
        // Arrange: a board name is on every page of its documents, so matching it as a whole term separates nothing.
        static bool IsCatalogName(string token) => token.Replace("-", "").Equals("F405WTE", StringComparison.OrdinalIgnoreCase)
            || token.Replace("-", "").Equals("M10Q5883", StringComparison.OrdinalIgnoreCase);

        // Act
        var plain = PartNumberDetector.Matches(query);
        var withCatalog = PartNumberDetector.Matches(query, IsCatalogName);

        // Assert
        plain.Should().BeTrue("without the catalog a board name looks like a part number");
        withCatalog.Should().BeFalse();
    }

    [Fact]
    public void Matches_PartNumberBesideAComponentName_IsStillTrue()
    {
        // Arrange
        static bool IsCatalogName(string token) => token.Equals("F405-WTE", StringComparison.OrdinalIgnoreCase);

        // Act
        var matches = PartNumberDetector.Matches("DLVR-L10D on the F405-WTE: which ARSPD parameters?", IsCatalogName);

        // Assert
        matches.Should().BeTrue();
    }

    [Fact]
    public void Matches_CyrillicLookalikeToken_IsNotAnIdentifier()
    {
        // Arrange: only Latin letters count, so a Ukrainian word with digits is not a part number.
        const string query = "приймач433 і датчик12345";

        // Act
        var matches = PartNumberDetector.Matches(query);

        // Assert
        matches.Should().BeFalse();
    }

    [Fact]
    public void Identifiers_SeveralTokens_ReturnsEachOnceAsWrittenSkippingCatalogNames()
    {
        // Arrange
        static bool IsCatalogName(string token) => token.Equals("F405-WTE", StringComparison.OrdinalIgnoreCase);

        // Act
        var found = PartNumberDetector.Identifiers("SAM-M10Q-00B and sam-m10q-00b on the F405-WTE with ME6206, TX5", IsCatalogName);

        // Assert
        found.Should().Equal("SAM-M10Q-00B", "ME6206");
    }

    [SkippableFact]
    public void Matches_EveryPartNumberCaseOfTheRepoSet_IsTrue()
    {
        // Arrange
        var dir = WingBuildHandbook.Tests.Catalog.RepoCatalogTests.FindRepoDataDir();
        Skip.If(dir is null, "running outside the repo checkout");
        var cases = RetrievalCase.ParseJsonl(File.ReadAllText(Path.Combine(Path.GetDirectoryName(dir)!, "..", "eval", "retrieval.jsonl")));

        // Act
        var missed = cases.Where(c => c.Tags?.Contains("part-number") == true && !PartNumberDetector.Matches(c.Query)).Select(c => c.Id).ToList();

        // Assert
        missed.Should().BeEmpty();
    }
}
