using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class SemanticVersionTests
{
    [Theory]
    [InlineData("0.0.0")]
    [InlineData("1.0.0")]
    [InlineData("1.2.3")]
    [InlineData("1.0.0-alpha")]
    [InlineData("1.0.0-alpha.1")]
    [InlineData("1.0.0-0.3.7")]
    [InlineData("1.0.0-x.7.z.92")]
    [InlineData("1.0.0+20130313144700")]
    [InlineData("1.0.0-beta+exp.sha.5114f85")]
    [InlineData("10.20.30-rc.1+build.5")]
    public void Parse_AcceptsValidVersions(string value)
    {
        var version = SemanticVersion.Parse(value);

        version.ToString().Should().Be(value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1")]
    [InlineData("1.2")]
    [InlineData("01.0.0")]
    [InlineData("1.02.0")]
    [InlineData("1.0.00")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0-alpha..1")]
    [InlineData("1.0.0-alpha.01")]
    [InlineData("1.0.0-alpha+")]
    [InlineData("1.0.0+build..1")]
    [InlineData("v1.0.0")]
    [InlineData("1.0.0 beta")]
    [InlineData("2147483648.0.0")]
    public void TryParse_RejectsInvalidVersions(string value)
    {
        var parsed = SemanticVersion.TryParse(value, out var version);

        parsed.Should().BeFalse();
        version.Should().BeNull();
    }

    [Fact]
    public void Parse_ThrowsForInvalidVersion()
    {
        var action = () => SemanticVersion.Parse("1.0");

        action.Should().Throw<FormatException>();
    }

    [Fact]
    public void Parse_ThrowsForNull()
    {
        var action = () => SemanticVersion.Parse(null!);

        action.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Parse_ExposesComponents()
    {
        var version = SemanticVersion.Parse("1.2.3-beta.4+build.5");

        version.Major.Should().Be(1);
        version.Minor.Should().Be(2);
        version.Patch.Should().Be(3);
        version.Prerelease.Should().Be("beta.4");
        version.BuildMetadata.Should().Be("build.5");
        version.IsPrerelease.Should().BeTrue();
    }

    [Fact]
    public void CompareTo_FollowsSemanticVersioningPrecedence()
    {
        var versions = new[]
        {
            "1.0.0-alpha",
            "1.0.0-alpha.1",
            "1.0.0-alpha.beta",
            "1.0.0-beta",
            "1.0.0-beta.2",
            "1.0.0-beta.11",
            "1.0.0-rc.1",
            "1.0.0",
        }.Select(SemanticVersion.Parse).ToArray();

        for (var index = 0; index < versions.Length - 1; index++)
        {
            versions[index].CompareTo(versions[index + 1]).Should().BeLessThan(0);
        }
    }

    [Fact]
    public void CompareTo_ComparesNumericPrereleaseIdentifiersNumerically()
    {
        var lower = SemanticVersion.Parse("1.0.0-alpha.2");
        var higher = SemanticVersion.Parse("1.0.0-alpha.10");

        lower.CompareTo(higher).Should().BeLessThan(0);
    }

    [Fact]
    public void CompareTo_IgnoresBuildMetadata()
    {
        var left = SemanticVersion.Parse("1.0.0+build.1");
        var right = SemanticVersion.Parse("1.0.0+build.2");

        left.CompareTo(right).Should().Be(0);
        left.Should().NotBe(right);
    }

    [Fact]
    public void CompareTo_TreatsReleaseAsHigherThanPrerelease()
    {
        var release = SemanticVersion.Parse("1.0.0");
        var prerelease = SemanticVersion.Parse("1.0.0-rc.1");

        release.CompareTo(prerelease).Should().BeGreaterThan(0);
        prerelease.CompareTo(release).Should().BeLessThan(0);
    }
}
