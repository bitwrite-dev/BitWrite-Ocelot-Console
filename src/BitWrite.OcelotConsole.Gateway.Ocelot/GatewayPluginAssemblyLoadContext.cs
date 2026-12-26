using System.Reflection;
using System.Runtime.Loader;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Loads one Plugin package in its own collectible AssemblyLoadContext.
/// </summary>
/// <remarks>
/// The Plugin's private managed dependencies are resolved relative to its
/// declared entry assembly. BitWrite contracts and Host-owned framework/Ocelot
/// assemblies are shared from the default context so Plugin instances retain
/// the Host's contract type identity. This is isolation and versioning support,
/// not a security sandbox.
/// </remarks>
public sealed class GatewayPluginAssemblyLoadContext : AssemblyLoadContext
{
    private static readonly string[] SharedAssemblyNames =
    [
        "BitWrite.OcelotConsole.Plugin.Abstractions",
        "BitWrite.OcelotConsole.Gateway.Abstractions",
    ];

    private static readonly string[] SharedAssemblyPrefixes =
    [
        "Ocelot",
        "Microsoft.AspNetCore.",
        "Microsoft.Extensions.",
        "System.",
        "netstandard",
        "mscorlib",
    ];

    private readonly AssemblyDependencyResolver _resolver;

    /// <summary>
    /// Creates a collectible load context for the specified Plugin entry assembly.
    /// </summary>
    /// <param name="entryAssemblyPath">The absolute path to the declared entry assembly.</param>
    /// <exception cref="ArgumentException">The path is not absolute or the file does not exist.</exception>
    public GatewayPluginAssemblyLoadContext(string entryAssemblyPath)
        : base($"BitWrite.Plugin:{Path.GetFileNameWithoutExtension(entryAssemblyPath)}:{Guid.NewGuid():N}", isCollectible: true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryAssemblyPath);
        if (!Path.IsPathFullyQualified(entryAssemblyPath))
        {
            throw new ArgumentException("The Plugin entry assembly path must be absolute.", nameof(entryAssemblyPath));
        }

        if (!File.Exists(entryAssemblyPath))
        {
            throw new FileNotFoundException("The declared Plugin entry assembly was not found.", entryAssemblyPath);
        }

        _resolver = new AssemblyDependencyResolver(entryAssemblyPath);
    }

    /// <inheritdoc />
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);

        var name = assemblyName.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (IsHostSharedAssembly(name))
        {
            return Default.LoadFromAssemblyName(assemblyName);
        }

        var assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);
        return assemblyPath is null ? null : LoadFromAssemblyPath(assemblyPath);
    }

    /// <inheritdoc />
    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        // Native/RID-specific Plugin dependencies are outside the Version 1 package contract.
        throw new DllNotFoundException(
            $"Native Plugin dependency '{unmanagedDllName}' is not supported by the Gateway Runtime.");
    }

    private static bool IsHostSharedAssembly(string assemblyName) =>
        SharedAssemblyNames.Contains(assemblyName, StringComparer.Ordinal) ||
        SharedAssemblyPrefixes.Any(prefix => assemblyName.StartsWith(prefix, StringComparison.Ordinal));
}
