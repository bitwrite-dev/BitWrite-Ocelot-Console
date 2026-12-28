namespace BitWrite.OcelotConsole.Application.Interfaces;

public sealed record PluginDefaultConfigurationRecord(
    int SchemaVersion,
    long RegistrationIncarnation,
    long Revision,
    string Configuration);

public interface IPluginDefaultConfigurationRepository
{
    Task<PluginDefaultConfigurationRecord?> GetAsync(
        string pluginId,
        CancellationToken cancellationToken = default);

    Task<bool> TrySaveAsync(
        string pluginId,
        long registrationIncarnation,
        long expectedRevision,
        string lockToken,
        string configuration,
        CancellationToken cancellationToken = default);

    Task<bool> TryDeleteFencedAsync(
        string pluginId,
        long registrationIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default);
}
