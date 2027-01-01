using Newtonsoft.Json;
using Ocelot.Configuration.ChangeTracking;
using Ocelot.Configuration.File;
using Ocelot.Configuration.Repository;
using Ocelot.Responses;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Ocelot file repository pinned to the single published <c>ocelot.json</c>.
/// </summary>
/// <remarks>
/// Ocelot 20's default repository reads and writes <c>ocelot.{Environment}.json</c>.
/// That conflicts with BitWrite's publication contract, where the environment selects
/// the Redis publication but every Node reads the same fixed file name.
/// </remarks>
public sealed class SingleFileConfigurationRepository : IFileConfigurationRepository
{
    private static readonly object FileLock = new();
    private readonly IOcelotConfigurationChangeTokenSource _changeTokenSource;
    private readonly string _filePath;

    /// <summary>
    /// Initializes a repository that reads and writes the fixed <c>ocelot.json</c> file.
    /// </summary>
    /// <param name="changeTokenSource">Signals Ocelot when the configuration file changes.</param>
    /// <param name="directory">Optional directory override, primarily for isolated tests.</param>
    public SingleFileConfigurationRepository(
        IOcelotConfigurationChangeTokenSource changeTokenSource,
        string? directory = null)
    {
        ArgumentNullException.ThrowIfNull(changeTokenSource);
        _changeTokenSource = changeTokenSource;
        _filePath = Path.Combine(directory ?? AppContext.BaseDirectory, "ocelot.json");
    }

    /// <summary>
    /// Reads the Ocelot configuration from the fixed <c>ocelot.json</c> file.
    /// </summary>
    /// <returns>The deserialized Ocelot file configuration.</returns>
    public Task<Response<FileConfiguration>> Get()
    {
        string json;
        lock (FileLock)
        {
            json = File.ReadAllText(_filePath);
        }

        var configuration = JsonConvert.DeserializeObject<FileConfiguration>(json)
            ?? throw new InvalidOperationException("The ocelot.json file contains no Ocelot configuration.");

        return Task.FromResult<Response<FileConfiguration>>(
            new OkResponse<FileConfiguration>(configuration));
    }

    /// <summary>
    /// Writes the Ocelot configuration to the fixed <c>ocelot.json</c> file.
    /// </summary>
    /// <param name="fileConfiguration">The configuration to persist.</param>
    /// <returns>A successful Ocelot response after the file is written.</returns>
    public Task<Response> Set(FileConfiguration fileConfiguration)
    {
        ArgumentNullException.ThrowIfNull(fileConfiguration);

        var json = JsonConvert.SerializeObject(fileConfiguration, Formatting.Indented);
        var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            lock (FileLock)
            {
                File.WriteAllText(temporaryPath, json);
                File.Move(temporaryPath, _filePath, overwrite: true);
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        _changeTokenSource.Activate();
        return Task.FromResult<Response>(new OkResponse());
    }
}
