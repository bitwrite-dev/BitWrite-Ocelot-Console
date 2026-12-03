using System.Text.Json;

namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

public sealed class ConfigurationDocumentTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void FromJson_ReturnsEmptyForMissingJson(string? json)
    {
        var document = ConfigurationDocument.FromJson(json);

        document.Should().BeSameAs(ConfigurationDocument.Empty);
        document.IsEmpty.Should().BeTrue();
        document.Json.Should().BeNull();
        document.Root.Should().BeNull();
    }

    [Fact]
    public void FromJson_ParsesObjectRoot()
    {
        var document = ConfigurationDocument.FromJson("""{"limit":100}""");

        document.IsEmpty.Should().BeFalse();
        document.Json.Should().Be("""{"limit":100}""");
        document.Root!.Value.ValueKind.Should().Be(JsonValueKind.Object);
        document.Root.Value.GetProperty("limit").GetInt32().Should().Be(100);
    }

    [Fact]
    public void FromJson_ParsesArrayRoot()
    {
        var document = ConfigurationDocument.FromJson("[1,2,3]");

        document.Root!.Value.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public void FromJson_ThrowsForInvalidJson()
    {
        Action act = () => ConfigurationDocument.FromJson("{]");

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void TryFromJson_ReturnsFalseForInvalidJson()
    {
        var succeeded = ConfigurationDocument.TryFromJson("{]", out var document, out var error);

        succeeded.Should().BeFalse();
        document.Should().BeNull();
        error.Should().Be("Configuration JSON is not valid.");
    }

    [Fact]
    public void TryFromJson_ReturnsDocumentForValidJson()
    {
        var succeeded = ConfigurationDocument.TryFromJson("""{"enabled":true}""", out var document, out var error);

        succeeded.Should().BeTrue();
        document.Should().NotBeNull();
        document!.Root!.Value.GetProperty("enabled").GetBoolean().Should().BeTrue();
        error.Should().BeNull();
    }
}
