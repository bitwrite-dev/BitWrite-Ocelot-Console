using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class PluginManifestSchemaVersionTests
{
    [Fact]
    public void Current_IsSupported()
    {
        PluginManifestSchemaVersion.Current.Major.Should().Be(1);
        PluginManifestSchemaVersion.Current.Minor.Should().Be(0);
        PluginManifestSchemaVersion.Current.IsSupported.Should().BeTrue();
        PluginManifestSchemaVersion.Current.ToString().Should().Be("1.0");
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("0.9")]
    [InlineData("2.0")]
    [InlineData("1.1")]
    public void Parse_AcceptsMajorMinorFormat(string value)
    {
        var version = PluginManifestSchemaVersion.Parse(value);

        version.ToString().Should().Be(value);
    }

    [Theory]
    [InlineData("1.0", true)]
    [InlineData("0.9", false)]
    [InlineData("1.1", false)]
    [InlineData("2.0", false)]
    [InlineData("2.1", false)]
    public void IsSupported_AcceptsOnlyKnownSchemaVersions(string value, bool expected)
    {
        PluginManifestSchemaVersion.Parse(value).IsSupported.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1")]
    [InlineData("1.0.0")]
    [InlineData("01.0")]
    [InlineData("1.00")]
    [InlineData("1.a")]
    [InlineData("a.1")]
    [InlineData("1.0-beta")]
    [InlineData(" 1.0")]
    [InlineData("1.0 ")]
    public void TryParse_RejectsInvalidValues(string value)
    {
        var parsed = PluginManifestSchemaVersion.TryParse(value, out var version);

        parsed.Should().BeFalse();
        version.Should().BeNull();
    }

    [Fact]
    public void TryParse_RejectsNull()
    {
        var parsed = PluginManifestSchemaVersion.TryParse(null, out var version);

        parsed.Should().BeFalse();
        version.Should().BeNull();
    }

    [Fact]
    public void Parse_RejectsInvalidValue()
    {
        var action = () => PluginManifestSchemaVersion.Parse("1.0.0");

        action.Should().Throw<FormatException>();
    }

    [Fact]
    public void Parse_RejectsNull()
    {
        var action = () => PluginManifestSchemaVersion.Parse(null!);

        action.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Equality_IsValueBased()
    {
        var left = PluginManifestSchemaVersion.Parse("1.0");
        var right = PluginManifestSchemaVersion.Parse("1.0");

        left.Should().Be(right);
        left.GetHashCode().Should().Be(right.GetHashCode());
    }
}
