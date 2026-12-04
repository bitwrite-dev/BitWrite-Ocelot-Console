using System.Reflection;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

public sealed class ConfigurationPluginAssemblyLoader
{
    public IReadOnlyList<IConfigurationPlugin> LoadFromDirectory(
        string directory,
        Action<string, Exception>? onError = null)
    {
        if (!Directory.Exists(directory))
        {
            return Array.Empty<IConfigurationPlugin>();
        }

        var plugins = new List<IConfigurationPlugin>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            try
            {
                plugins.AddRange(LoadFromAssembly(path));
            }
            catch (Exception exception)
            {
                onError?.Invoke(path, exception);
            }
        }

        return plugins;
    }

    public IReadOnlyList<IConfigurationPlugin> LoadFromAssembly(string assemblyPath)
    {
        var fullPath = Path.GetFullPath(assemblyPath);
        var context = new ConfigurationPluginLoadContext(fullPath);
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

    private static IReadOnlyList<IConfigurationPlugin> Instantiate(Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = exception.Types.OfType<Type>().ToArray();
        }

        var plugins = new List<IConfigurationPlugin>();
        foreach (var type in types)
        {
            if (!type.IsClass || type.IsAbstract)
            {
                continue;
            }

            if (!typeof(IConfigurationPlugin).IsAssignableFrom(type))
            {
                continue;
            }

            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                continue;
            }

            try
            {
                if (Activator.CreateInstance(type) is IConfigurationPlugin plugin)
                {
                    plugins.Add(plugin);
                }
            }
            catch
            {
            }
        }

        return plugins;
    }
}
