using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class PluginIdTests
{
    [Theory]
    [InlineData("plugin-rate-limiting")]
    [InlineData("com.example.rate-limiting")]
    [InlineData("Plugin_1")]
    [InlineData("a")]
    public void Create_AcceptsValidIdentifiers(string value)
    {
        var pluginId = PluginId.Create(value);

        pluginId.Value.Should().Be(value);
        pluginId.ToString().Should().Be(value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" plugin")]
    [InlineData("plugin ")]
    [InlineData(".plugin")]
    [InlineData("plugin.")]
    [InlineData("-plugin")]
    [InlineData("plugin-")]
    [InlineData("_plugin")]
    [InlineData("plugin_")]
    [InlineData("plugin name")]
    [InlineData("plugin/name")]
    [InlineData("plugin@name")]
    public void Create_RejectsInvalidIdentifiers(string value)
    {
        var action = () => PluginId.Create(value);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_RejectsNull()
    {
        var action = () => PluginId.Create(null!);

        action.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Create_AcceptsMaxLengthIdentifier()
    {
        var value = new string('a', PluginId.MaxLength);

        var pluginId = PluginId.Create(value);

        pluginId.Value.Should().Be(value);
    }

    [Fact]
    public void Create_RejectsOverlongIdentifier()
    {
        var value = new string('a', PluginId.MaxLength + 1);

        var action = () => PluginId.Create(value);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TryCreate_ReturnsFalseAndNullForInvalidIdentifier()
    {
        var created = PluginId.TryCreate("plugin name", out var pluginId);

        created.Should().BeFalse();
        pluginId.Should().BeNull();
    }

    [Fact]
    public void TryCreate_ReturnsTrueAndValueForValidIdentifier()
    {
        var created = PluginId.TryCreate("plugin-rate-limiting", out var pluginId);

        created.Should().BeTrue();
        pluginId.Should().NotBeNull();
        pluginId!.Value.Should().Be("plugin-rate-limiting");
    }

    [Fact]
    public void Equality_IsValueBased()
    {
        var left = PluginId.Create("plugin-rate-limiting");
        var right = PluginId.Create("plugin-rate-limiting");

        left.Should().Be(right);
        left.GetHashCode().Should().Be(right.GetHashCode());
    }

    [Fact]
    public void Equality_IsCaseSensitive()
    {
        var lower = PluginId.Create("plugin-rate-limiting");
        var upper = PluginId.Create("Plugin-Rate-Limiting");

        lower.Should().NotBe(upper);
    }
}
