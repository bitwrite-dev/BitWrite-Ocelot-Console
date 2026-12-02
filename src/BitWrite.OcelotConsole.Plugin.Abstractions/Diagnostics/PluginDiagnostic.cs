using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

/// <summary>
/// A structured, actionable diagnostic produced while discovering, validating,
/// registering, activating, or running a Plugin.
/// </summary>
/// <remarks>
/// <para>
/// Messages must be safe to surface to operators: they must not contain secrets,
/// configuration values, tokens, or other sensitive data. Use the optional
/// <see cref="Path"/> to identify a configuration location instead of embedding
/// the value in <see cref="Message"/>.
/// </para>
/// <para>
/// Consumers should branch on <see cref="Code"/> and <see cref="Stage"/>, not on
/// <see cref="Message"/> text, because messages may be clarified without a
/// contract change.
/// </para>
/// </remarks>
public sealed record PluginDiagnostic
{
    /// <summary>
    /// Initializes a new diagnostic.
    /// </summary>
    /// <param name="code">The stable diagnostic code.</param>
    /// <param name="severity">The diagnostic severity.</param>
    /// <param name="stage">The lifecycle stage that produced the diagnostic.</param>
    /// <param name="message">An actionable, secret-free message.</param>
    /// <param name="pluginId">The Plugin identity when known.</param>
    /// <param name="capabilityId">The Capability identity when known.</param>
    /// <param name="path">An optional configuration or document path.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="code"/> or <paramref name="message"/> is empty or whitespace,
    /// or <paramref name="code"/> is not a valid contract identifier.
    /// </exception>
    public PluginDiagnostic(
        string code,
        DiagnosticSeverity severity,
        DiagnosticStage stage,
        string message,
        PluginId? pluginId = null,
        CapabilityId? capabilityId = null,
        string? path = null)
    {
        if (!ContractIdentifier.IsValid(code))
        {
            throw new ArgumentException(
                "A diagnostic code must be 1-128 ASCII characters, start and end with a letter or digit, " +
                "and contain only letters, digits, dots, hyphens, or underscores.",
                nameof(code));
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("A diagnostic message is required.", nameof(message));
        }

        Code = code;
        Severity = severity;
        Stage = stage;
        Message = message;
        PluginId = pluginId;
        CapabilityId = capabilityId;
        Path = path;
    }

    /// <summary>
    /// The stable diagnostic code.
    /// </summary>
    public string Code { get; }

    /// <summary>
    /// The diagnostic severity.
    /// </summary>
    public DiagnosticSeverity Severity { get; }

    /// <summary>
    /// The lifecycle stage that produced the diagnostic.
    /// </summary>
    public DiagnosticStage Stage { get; }

    /// <summary>
    /// The actionable, secret-free message.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// The Plugin identity when known.
    /// </summary>
    public PluginId? PluginId { get; }

    /// <summary>
    /// The Capability identity when known.
    /// </summary>
    public CapabilityId? CapabilityId { get; }

    /// <summary>
    /// An optional configuration or document path.
    /// </summary>
    public string? Path { get; }

    /// <inheritdoc />
    public override string ToString() => $"{Stage}: {Code}: {Message}";
}
