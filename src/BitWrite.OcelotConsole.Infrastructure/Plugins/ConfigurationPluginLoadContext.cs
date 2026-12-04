using System.Reflection;
using System.Runtime.Loader;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

internal sealed class ConfigurationPluginLoadContext : AssemblyLoadContext
{
    private static readonly HashSet<string> SharedAssemblyNames = new(StringComparer.Ordinal)
    {
        typeof(IConfigurationPlugin).Assembly.GetName().Name!,
        typeof(PluginManifest).Assembly.GetName().Name!,
    };

    private readonly AssemblyDependencyResolver? _resolver;

    public ConfigurationPluginLoadContext(string pluginAssemblyPath)
        : base($"ConfigurationPlugin:{Path.GetFileNameWithoutExtension(pluginAssemblyPath)}", isCollectible: true)
    {
        var depsJson = Path.ChangeExtension(pluginAssemblyPath, ".deps.json");
        _resolver = File.Exists(depsJson)
            ? new AssemblyDependencyResolver(pluginAssemblyPath)
            : null;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not null && SharedAssemblyNames.Contains(assemblyName.Name))
        {
            return assemblyName.Name == typeof(IConfigurationPlugin).Assembly.GetName().Name
                ? typeof(IConfigurationPlugin).Assembly
                : typeof(PluginManifest).Assembly;
        }

        var path = _resolver?.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }
}
