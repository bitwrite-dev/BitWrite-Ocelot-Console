using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// One problem found while validating a Plugin-aware Snapshot.
/// </summary>
public sealed record SnapshotValidationDiagnostic(
    string Code,
    string Message,
    string? Path = null,
    PluginId? PluginId = null);

/// <summary>
/// The outcome of validating one Snapshot.
/// </summary>
public sealed record SnapshotValidationOutcome(
    bool IsValid,
    IReadOnlyList<SnapshotValidationDiagnostic> Diagnostics);

/// <summary>
/// The stable package metadata needed to validate one captured Gateway Plugin.
/// </summary>
public sealed record CapturedGatewayPluginValidationMetadata(
    ConfigurationSchema? Schema,
    IReadOnlyList<string> SupportedOcelotVersions);

/// <summary>
/// Validates a complete Plugin-aware Snapshot before it is sealed or applied.
/// </summary>
/// <remarks>
/// Validation checks artifact completeness and cross-artifact consistency,
/// schemas for any carried Plugin configuration, compatibility available from
/// the configuration catalog, Ocelot output and Plugin Lock completeness. Snapshot
/// creation separately verifies the exact Plugin registration/version/digest
/// under Plugin fencing immediately before persistence. This validator checks
/// the serialized plan against the PE-04.06 contract; it never recomputes
/// activation, Configuration precedence, Route mapping, or ordering.
/// </remarks>
public interface ISnapshotValidator
{
    /// <summary>
    /// Validates a Snapshot for the given Ocelot version.
    /// </summary>
    /// <remarks>
    /// Checks artifact completeness and consistency, the serialized plan, the
    /// Plugin lock and the Ocelot document using only the Snapshot's own
    /// immutable artifacts. It never consults the mutable Plugin catalog, so a
    /// persisted Snapshot does not become invalid because a Plugin was later
    /// removed from the catalog.
    /// </remarks>
    /// <param name="snapshot">The Snapshot to validate.</param>
    /// <param name="ocelotVersion">The Ocelot version the deployment targets.</param>
    SnapshotValidationOutcome Validate(Snapshot snapshot, OcelotVersion ocelotVersion);

    /// <summary>
    /// Validates a Snapshot before it is sealed, additionally checking the
    /// current Plugin catalog and the Gateway Plugin metadata captured from the
    /// exact registrations (package schema and compatibility).
    /// </summary>
    /// <param name="snapshot">The Snapshot to validate.</param>
    /// <param name="ocelotVersion">The Ocelot version the deployment targets.</param>
    SnapshotValidationOutcome ValidateForSealing(
        Snapshot snapshot,
        OcelotVersion ocelotVersion,
        IReadOnlyDictionary<string, CapturedGatewayPluginValidationMetadata>? capturedGatewayPlugins = null);
}
