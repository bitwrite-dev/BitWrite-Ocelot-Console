using System.Reflection;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

public sealed class ConfigurationPluginAssemblyLoader
{
    public ConfigurationPluginDiscovery DiscoverFromDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return new ConfigurationPluginDiscovery(
                Array.Empty<DiscoveredConfigurationPlugin>(),
                new[]
                {
                    new PluginDiagnostic(
                        PluginDiscoveryDiagnosticCodes.DirectoryMissing,
                        DiagnosticSeverity.Warning,
                        DiagnosticStage.Discovery,
                        $"The plugin directory '{directory}' does not exist, so no plugins were discovered.")
                });
        }

        string[] paths;
        try
        {
            paths = Directory
                .EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception exception)
        {
            return new ConfigurationPluginDiscovery(
                Array.Empty<DiscoveredConfigurationPlugin>(),
                new[]
                {
                    new PluginDiagnostic(
                        PluginDiscoveryDiagnosticCodes.DirectoryUnreadable,
                        DiagnosticSeverity.Error,
                        DiagnosticStage.Discovery,
                        $"The plugin directory '{directory}' could not be read: {DescribeException(exception)}")
                });
        }

        var plugins = new List<DiscoveredConfigurationPlugin>();
        foreach (var path in paths)
        {
            var discovery = DiscoverFromAssembly(path);
            plugins.AddRange(discovery.Plugins);
        }

        return new ConfigurationPluginDiscovery(plugins, Array.Empty<PluginDiagnostic>());
    }

    public ConfigurationPluginDiscovery DiscoverFromAssembly(string assemblyPath)
    {
        var fullPath = Path.GetFullPath(assemblyPath);
        var context = new ConfigurationPluginLoadContext(fullPath);

        Assembly assembly;
        try
        {
            assembly = context.LoadFromAssemblyPath(fullPath);
        }
        catch (Exception exception)
        {
            context.Unload();
            return new ConfigurationPluginDiscovery(
                new[]
                {
                    new DiscoveredConfigurationPlugin(
                        null,
                        fullPath,
                        new[]
                        {
                            new PluginDiagnostic(
                                PluginDiscoveryDiagnosticCodes.AssemblyLoadFailed,
                                DiagnosticSeverity.Error,
                                DiagnosticStage.Discovery,
                                $"Failed to load plugin assembly '{fullPath}': {DescribeException(exception)}",
                                path: fullPath)
                        })
                },
                Array.Empty<PluginDiagnostic>());
        }

        return Instantiate(assembly, fullPath);
    }

    private static ConfigurationPluginDiscovery Instantiate(Assembly assembly, string assemblyPath)
    {
        var diagnostics = new List<PluginDiagnostic>();
        Type[] types;

        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = exception.Types.OfType<Type>().ToArray();
            diagnostics.Add(new PluginDiagnostic(
                PluginDiscoveryDiagnosticCodes.AssemblyTypesLoadFailed,
                DiagnosticSeverity.Error,
                DiagnosticStage.Discovery,
                $"Some types could not be loaded from plugin assembly '{assemblyPath}': {DescribeLoaderExceptions(exception)}",
                path: assemblyPath));
        }
        catch (Exception exception)
        {
            return new ConfigurationPluginDiscovery(
                new[]
                {
                    new DiscoveredConfigurationPlugin(
                        null,
                        assemblyPath,
                        new[]
                        {
                            new PluginDiagnostic(
                                PluginDiscoveryDiagnosticCodes.AssemblyTypesLoadFailed,
                                DiagnosticSeverity.Error,
                                DiagnosticStage.Discovery,
                                $"Failed to inspect plugin assembly '{assemblyPath}': {DescribeException(exception)}",
                                path: assemblyPath)
                        })
                },
                Array.Empty<PluginDiagnostic>());
        }

        var plugins = new List<DiscoveredConfigurationPlugin>();
        foreach (var type in types
            .Where(type => type.IsClass && !type.IsAbstract)
            .Where(type => typeof(IConfigurationPlugin).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            var typeName = type.FullName ?? type.Name;

            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                plugins.Add(new DiscoveredConfigurationPlugin(
                    null,
                    assemblyPath,
                    new[]
                    {
                        new PluginDiagnostic(
                            PluginDiscoveryDiagnosticCodes.ConstructorMissing,
                            DiagnosticSeverity.Error,
                            DiagnosticStage.Discovery,
                            $"Plugin type '{typeName}' must expose a public parameterless constructor.",
                            path: typeName)
                    }));
                continue;
            }

            try
            {
                if (Activator.CreateInstance(type) is IConfigurationPlugin plugin)
                {
                    plugins.Add(new DiscoveredConfigurationPlugin(
                        plugin,
                        assemblyPath,
                        Array.Empty<PluginDiagnostic>()));
                    continue;
                }

                plugins.Add(new DiscoveredConfigurationPlugin(
                    null,
                    assemblyPath,
                    new[]
                    {
                        new PluginDiagnostic(
                            PluginDiscoveryDiagnosticCodes.ConstructorFailed,
                            DiagnosticSeverity.Error,
                            DiagnosticStage.Discovery,
                            $"Plugin type '{typeName}' could not be created as an IConfigurationPlugin.",
                            path: typeName)
                    }));
            }
            catch (Exception exception)
            {
                plugins.Add(new DiscoveredConfigurationPlugin(
                    null,
                    assemblyPath,
                    new[]
                    {
                        new PluginDiagnostic(
                            PluginDiscoveryDiagnosticCodes.ConstructorFailed,
                            DiagnosticSeverity.Error,
                            DiagnosticStage.Discovery,
                            $"Plugin type '{typeName}' failed to initialize: {DescribeException(exception)}",
                            path: typeName)
                    }));
            }
        }

        return new ConfigurationPluginDiscovery(plugins, diagnostics);
    }

    private static string DescribeLoaderExceptions(ReflectionTypeLoadException exception)
    {
        var messages = exception.LoaderExceptions
            .Where(loaderException => loaderException is not null)
            .Select(loaderException => DescribeException(loaderException!))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return messages.Length == 0
            ? "No loader exception details were provided."
            : string.Join("; ", messages);
    }

    private static string DescribeException(Exception exception)
    {
        var actual = exception is TargetInvocationException { InnerException: not null } invocation
            ? invocation.InnerException!
            : exception;

        return $"{actual.GetType().Name}: {actual.Message}";
    }
}
