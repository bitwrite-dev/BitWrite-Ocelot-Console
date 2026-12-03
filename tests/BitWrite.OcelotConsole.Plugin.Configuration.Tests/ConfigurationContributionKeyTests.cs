namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

public sealed class ConfigurationContributionKeyTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("rate-limiting")]
    [InlineData("com.example.rate_limiting")]
    [InlineData("A1.b-2_c")]
    public void Create_AcceptsValidKeys(string value)
    {
        var key = ConfigurationContributionKey.Create(value);

        key.Value.Should().Be(value);
        key.ToString().Should().Be(value);
    }

    [Fact]
    public void Create_AcceptsMaximumLengthKey()
    {
        var value = new string('a', ConfigurationContributionKey.MaxLength);

        var key = ConfigurationContributionKey.Create(value);

        key.Value.Should().Be(value);
    }

    [Fact]
    public void Create_RejectsNull()
    {
        Action act = () => ConfigurationContributionKey.Create(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("-limit")]
    [InlineData("limit-")]
    [InlineData(".limit")]
    [InlineData("limit.")]
    [InlineData("limit value")]
    [InlineData("limit/rate")]
    [InlineData("limit:rate")]
    [InlineData("limit-é")]
    public void Create_RejectsInvalidKeys(string value)
    {
        Action act = () => ConfigurationContributionKey.Create(value);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_RejectsKeyLongerThanMaximum()
    {
        var value = new string('a', ConfigurationContributionKey.MaxLength + 1);

        Action act = () => ConfigurationContributionKey.Create(value);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TryCreate_ReturnsKeyForValidValue()
    {
        var succeeded = ConfigurationContributionKey.TryCreate("rate-limiting", out var key);

        succeeded.Should().BeTrue();
        key!.Value.Should().Be("rate-limiting");
    }

    [Fact]
    public void TryCreate_ReturnsFalseForInvalidValue()
    {
        var succeeded = ConfigurationContributionKey.TryCreate("rate limiting", out var key);

        succeeded.Should().BeFalse();
        key.Should().BeNull();
    }
}
