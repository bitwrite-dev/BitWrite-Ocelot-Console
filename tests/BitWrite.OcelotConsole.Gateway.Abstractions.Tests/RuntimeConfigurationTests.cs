using System.Text.Json;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeConfigurationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void FromJson_ReturnsEmptyForMissingJson(string? json)
    {
        var configuration = RuntimeConfiguration.FromJson(json);

        configuration.Should().BeSameAs(RuntimeConfiguration.Empty);
        configuration.IsEmpty.Should().BeTrue();
        configuration.Json.Should().BeNull();
        configuration.Root.Should().BeNull();
    }

    [Fact]
    public void FromJson_ParsesObjectRoot()
    {
        var configuration = RuntimeConfiguration.FromJson("""{"enabled":true}""");

        configuration.IsEmpty.Should().BeFalse();
        configuration.Json.Should().Be("""{"enabled":true}""");
        configuration.Root!.Value.ValueKind.Should().Be(JsonValueKind.Object);
        configuration.Root.Value.GetProperty("enabled").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void FromJson_ParsesArrayRoot()
    {
        var configuration = RuntimeConfiguration.FromJson("[1,2,3]");

        configuration.Root!.Value.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public void FromJson_ThrowsForInvalidJson()
    {
        Action act = () => RuntimeConfiguration.FromJson("{]");

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void TryFromJson_ReturnsFalseForInvalidJson()
    {
        var succeeded = RuntimeConfiguration.TryFromJson("{]", out var configuration, out var error);

        succeeded.Should().BeFalse();
        configuration.Should().BeNull();
        error.Should().Be("Runtime configuration JSON is not valid.");
    }

    [Fact]
    public void TryFromJson_ReturnsConfigurationForValidJson()
    {
        var succeeded = RuntimeConfiguration.TryFromJson("""{"enabled":true}""", out var configuration, out var error);

        succeeded.Should().BeTrue();
        configuration.Should().NotBeNull();
        configuration!.Root!.Value.GetProperty("enabled").GetBoolean().Should().BeTrue();
        error.Should().BeNull();
    }
}
