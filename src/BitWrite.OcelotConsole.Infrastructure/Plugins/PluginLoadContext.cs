using System.Reflection;
using System.Runtime.Loader;
using BitWrite.OcelotConsole.Domain.Plugins;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

/// <summary>
/// Loads one plugin assembly in isolation while sharing the host's Domain
/// assembly, so <see cref="IOcelotPlugin"/> has a single type identity across
/// the host and every plugin.
/// </summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private static readonly string DomainAssemblyName =
        typeof(IOcelotPlugin).Assembly.GetName().Name!;

    private readonly AssemblyDependencyResolver? _resolver;

    public PluginLoadContext(string pluginAssemblyPath)
        : base($"Plugin:{Path.GetFileNameWithoutExtension(pluginAssemblyPath)}", isCollectible: true)
    {
        // AssemblyDependencyResolver needs the plugin's .deps.json. A plugin that
        // is referenced by a test (or copied without its deps) may not have one;
        // in that case the shared Domain assembly and the default context still
        // cover everything the plugin needs.
        var depsJson = Path.ChangeExtension(pluginAssemblyPath, ".deps.json");
        _resolver = File.Exists(depsJson)
            ? new AssemblyDependencyResolver(pluginAssemblyPath)
            : null;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // The host owns the contract assembly. Returning the host's copy is what
        // keeps IOcelotPlugin from becoming two incompatible types.
        if (string.Equals(assemblyName.Name, DomainAssemblyName, StringComparison.Ordinal))
            return typeof(IOcelotPlugin).Assembly;

        var path = _resolver?.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }
}
