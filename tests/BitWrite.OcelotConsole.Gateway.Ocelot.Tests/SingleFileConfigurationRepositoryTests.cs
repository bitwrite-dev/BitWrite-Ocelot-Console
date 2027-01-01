using FluentAssertions;
using Moq;
using Ocelot.Configuration.ChangeTracking;
using Ocelot.Configuration.File;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class SingleFileConfigurationRepositoryTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("ocelot-single-file-").FullName;
    private readonly Mock<IOcelotConfigurationChangeTokenSource> _changeToken = new();

    [Fact]
    public async Task GetReadsOcelotJsonRegardlessOfEnvironmentSpecificFiles()
    {
        File.WriteAllText(Path.Combine(_directory, "ocelot.json"),
            """{"Routes":[{"Key":"single-file"}],"GlobalConfiguration":{}}""");
        File.WriteAllText(Path.Combine(_directory, "ocelot.Pe030215400.json"),
            """{"Routes":[{"Key":"environment-specific"}],"GlobalConfiguration":{}}""");

        var repository = new SingleFileConfigurationRepository(_changeToken.Object, _directory);
        var result = await repository.Get();

        result.IsError.Should().BeFalse();
        result.Data!.Routes.Should().ContainSingle().Which.Key.Should().Be("single-file");
    }

    [Fact]
    public async Task SetWritesTheSingleFileAndActivatesReload()
    {
        var repository = new SingleFileConfigurationRepository(_changeToken.Object, _directory);
        var result = await repository.Set(new FileConfiguration());

        result.IsError.Should().BeFalse();
        File.Exists(Path.Combine(_directory, "ocelot.json")).Should().BeTrue();
        Directory.GetFiles(_directory, "ocelot.*.json").Should().BeEmpty();
        _changeToken.Verify(source => source.Activate(), Times.Once);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
