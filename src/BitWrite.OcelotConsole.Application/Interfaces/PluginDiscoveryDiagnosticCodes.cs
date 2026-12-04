namespace BitWrite.OcelotConsole.Application.Interfaces;

public static class PluginDiscoveryDiagnosticCodes
{
    public const string DirectoryMissing = "plugin.discovery.directory.missing";
    public const string DirectoryUnreadable = "plugin.discovery.directory.unreadable";
    public const string AssemblyLoadFailed = "plugin.discovery.assembly.loadFailed";
    public const string AssemblyTypesLoadFailed = "plugin.discovery.assembly.typesLoadFailed";
    public const string ConstructorMissing = "plugin.discovery.constructor.missing";
    public const string ConstructorFailed = "plugin.discovery.constructor.failed";
    public const string DuplicatePluginId = "plugin.discovery.plugin.duplicate";
    public const string DuplicateCapabilityId = "plugin.discovery.capability.duplicate";
    public const string RequiredDependencyMissing = "plugin.discovery.dependency.requiredMissing";
    public const string OptionalDependencyMissing = "plugin.discovery.dependency.optionalMissing";
}
