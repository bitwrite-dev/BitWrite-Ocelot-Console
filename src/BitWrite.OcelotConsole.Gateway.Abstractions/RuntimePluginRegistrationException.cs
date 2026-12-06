using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Thrown when explicit Runtime Plugin registrations cannot form a valid catalog.
/// </summary>
/// <remarks>
/// The exception carries every error diagnostic discovered during registration
/// validation so an operator can fix all problems in one pass. Messages are
/// secret-free and identify the Plugin and Capability identities involved.
/// </remarks>
public sealed class RuntimePluginRegistrationException : Exception
{
    /// <summary>
    /// Initializes a new registration exception.
    /// </summary>
    /// <param name="diagnostics">The error diagnostics that caused registration to fail.</param>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostics"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="diagnostics"/> is empty.</exception>
    public RuntimePluginRegistrationException(IReadOnlyList<PluginDiagnostic> diagnostics)
        : base(CreateMessage(diagnostics))
    {
        Diagnostics = diagnostics;
    }

    /// <summary>
    /// The error diagnostics that caused registration to fail.
    /// </summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }

    private static string CreateMessage(IReadOnlyList<PluginDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        if (diagnostics.Count == 0)
        {
            throw new ArgumentException(
                "At least one diagnostic is required.",
                nameof(diagnostics));
        }

        var lines = diagnostics.Select(diagnostic => $"- {diagnostic}");
        return "Runtime Plugin registration failed:" + Environment.NewLine +
               string.Join(Environment.NewLine, lines);
    }
}
