using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json;
using Ocelot.Configuration.ChangeTracking;
using Ocelot.Configuration.File;
using Ocelot.Configuration.Repository;
using Ocelot.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class SingleFileConfigurationRepositoryTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("ocelot-single-file-").FullName;
    private readonly string _previousBaseDirectory;
    private readonly Mock<IOcelotConfigurationChangeTokenSource> _changeToken = new();

    public SingleFileConfigurationRepositoryTests()
    {
        _previousBaseDirectory = AppContext.BaseDirectory;
    }

    [Fact]
    public async Task GetReadsOcelotJsonRegardlessOfHostingEnvironment()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ocelot.json");
        var previous = File.Exists(path) ? File.ReadAllText(path) : null;
        try
        {
            File.WriteAllText(path,
                """{"Routes":[{"Key":"single-file"}],"GlobalConfiguration":{}}""");
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "ocelot.Pe030215400.json"),
                """{"Routes":[{"Key":"environment-specific"}],"GlobalConfiguration":{}}""");

            var repository = new SingleFileConfigurationRepository(_changeToken.Object);
            var result = await repository.Get();

            result.IsError.Should().BeFalse();
            result.Data.Routes.Should().ContainSingle().Which.Key.Should().Be("single-file");
        }
        finally
        {
            File.Delete(Path.Combine(AppContext.BaseDirectory, "ocelot.Pe030215400.json"));
            if (previous is null)
                File.Delete(path);
            else
                File.WriteAllText(path, previous);
        }
    }

    [Fact]
    public async Task SetWritesOnlyOcelotJsonAndActivatesReload()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ocelot.json");
        var previous = File.Exists(path) ? File.ReadAllText(path) : null;
        try
        {
            var repository = new SingleFileConfigurationRepository(_changeToken.Object);
            var configuration = new FileConfiguration();
            var result = await repository.Set(configuration);

            result.IsError.Should().BeFalse();
            File.Exists(path).Should().BeTrue();
            _changeToken.Verify(source => source.Activate(), Times.Once);
        }
        finally
        {
            if (previous is null)
                File.Delete(path);
            else
                File.WriteAllText(path, previous);
        }
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }
}
