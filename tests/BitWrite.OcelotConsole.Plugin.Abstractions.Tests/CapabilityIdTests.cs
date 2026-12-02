using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class CapabilityIdTests
{
    [Theory]
    [InlineData("plugin-rate-limiting")]
    [InlineData("com.example.rate-limiting.request")]
    [InlineData("Capability_1")]
    public void Create_AcceptsValidIdentifiers(string value)
    {
        var capabilityId = CapabilityId.Create(value);

        capabilityId.Value.Should().Be(value);
        capabilityId.ToString().Should().Be(value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" capability")]
    [InlineData("capability ")]
    [InlineData(".capability")]
    [InlineData("capability.")]
    [InlineData("capability/name")]
    public void Create_RejectsInvalidIdentifiers(string value)
    {
        var action = () => CapabilityId.Create(value);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_RejectsNull()
    {
        var action = () => CapabilityId.Create(null!);

        action.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Create_RejectsOverlongIdentifier()
    {
        var value = new string('a', CapabilityId.MaxLength + 1);

        var action = () => CapabilityId.Create(value);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TryCreate_ReturnsFalseAndNullForInvalidIdentifier()
    {
        var created = CapabilityId.TryCreate("capability/name", out var capabilityId);

        created.Should().BeFalse();
        capabilityId.Should().BeNull();
    }

    [Fact]
    public void Equality_IsValueBased()
    {
        var left = CapabilityId.Create("com.example.rate-limiting.request");
        var right = CapabilityId.Create("com.example.rate-limiting.request");

        left.Should().Be(right);
        left.GetHashCode().Should().Be(right.GetHashCode());
    }
}
