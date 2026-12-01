using System.Reflection;
using BitWrite.OcelotConsole.Domain.Plugins;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

/// <summary>
/// Loads <see cref="IOcelotPlugin"/> implementations from plugin assemblies.
/// </summary>
public sealed class PluginAssemblyLoader
{
    /// <summary>
    /// Loads every plugin assembly in <paramref name="directory"/>. Non-plugin
    /// DLLs are ignored. A file that fails to load is reported through
    /// <paramref name="onError"/> and skipped, so one bad plugin cannot stop the
    /// others.
    /// </summary>
    public IReadOnlyList<IOcelotPlugin> LoadFromDirectory(
        string directory,
        Action<string, Exception>? onError = null)
    {
        if (!Directory.Exists(directory)) return Array.Empty<IOcelotPlugin>();

        var plugins = new List<IOcelotPlugin>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            try
            {
                plugins.AddRange(LoadFromAssembly(path));
            }
            catch (Exception ex)
            {
                onError?.Invoke(path, ex);
            }
        }

        return plugins;
    }

    /// <summary>
    /// Loads the plugins declared by a single assembly.
    /// </summary>
    public IReadOnlyList<IOcelotPlugin> LoadFromAssembly(string assemblyPath)
    {
        var fullPath = Path.GetFullPath(assemblyPath);
        var context = new PluginLoadContext(fullPath);
        try
        {
            var assembly = context.LoadFromAssemblyPath(fullPath);
            return Instantiate(assembly);
        }
        catch
        {
            context.Unload();
            throw;
        }
    }

    private static IReadOnlyList<IOcelotPlugin> Instantiate(Assembly assembly)
    {
        var plugins = new List<IOcelotPlugin>();

        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.OfType<Type>().ToArray();
        }

        foreach (var type in types)
        {
            if (!type.IsClass || type.IsAbstract) continue;
            if (!typeof(IOcelotPlugin).IsAssignableFrom(type)) continue;
            if (type.GetConstructor(Type.EmptyTypes) is null) continue;

            try
            {
                if (Activator.CreateInstance(type) is IOcelotPlugin plugin)
                    plugins.Add(plugin);
            }
            catch
            {
                // A plugin that cannot be constructed is simply not available.
            }
        }

        return plugins;
    }
}
