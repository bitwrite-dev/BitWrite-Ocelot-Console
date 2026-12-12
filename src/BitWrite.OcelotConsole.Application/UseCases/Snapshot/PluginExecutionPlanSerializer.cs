using System.Text;
using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

/// <summary>
/// Serializes the immutable PE-04.06 <see cref="PluginExecutionPlan"/> into the
/// <c>bitwrite.extensions.json</c> artifact.
/// </summary>
/// <remarks>
/// Serialization is a faithful projection of the plan contract: it never
/// re-resolves activation, merges configuration, re-maps Routes, or re-orders
/// Plugins. Route keys are written in ordinal order so the artifact is
/// deterministic regardless of dictionary enumeration order.
/// </remarks>
public static class PluginExecutionPlanSerializer
{
    /// <summary>The schema version of the extensions artifact.</summary>
    public const string SchemaVersion = "1.0";

    /// <summary>The artifact kind marker.</summary>
    public const string Kind = "bitwrite.extensions";

    /// <summary>
    /// Serializes a plan to canonical JSON.
    /// </summary>
    /// <param name="plan">The plan to serialize.</param>
    /// <returns>The canonical <c>bitwrite.extensions.json</c> content.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/> is <see langword="null"/>.</exception>
    public static string Serialize(PluginExecutionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", Kind);
            writer.WriteString("schemaVersion", SchemaVersion);
            writer.WritePropertyName("plan");
            WritePlan(writer, plan);
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(Encoding.UTF8.GetString(stream.ToArray()));
    }

    /// <summary>
    /// Reads a plan from <c>bitwrite.extensions.json</c> content.
    /// </summary>
    /// <remarks>
    /// The read side is the shared implementation in <see cref="PluginExecutionPlanJson"/>,
    /// used by the Gateway Node as well.
    /// </remarks>
    /// <exception cref="ArgumentException">The content is not a valid plan artifact.</exception>
    public static PluginExecutionPlan Deserialize(string? json) => PluginExecutionPlanJson.Read(json);

    private static void WritePlan(Utf8JsonWriter writer, PluginExecutionPlan plan)
    {
        writer.WriteStartObject();
        writer.WriteNumber("contractVersion", plan.ContractVersion);
        writer.WriteString("gatewayDeploymentId", plan.GatewayDeploymentId);

        writer.WritePropertyName("gatewayPlugins");
        WriteEntries(writer, plan.GatewayPlugins);

        writer.WritePropertyName("serviceRoutePlans");
        writer.WriteStartObject();
        foreach (var pair in plan.ServiceRoutePlans.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            writer.WritePropertyName(pair.Key);
            writer.WriteStartObject();
            writer.WriteString("routeKey", pair.Value.RouteKey);
            writer.WritePropertyName("plugins");
            WriteEntries(writer, pair.Value.Plugins);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static void WriteEntries(
        Utf8JsonWriter writer,
        IEnumerable<PluginExecutionEntry> entries)
    {
        writer.WriteStartArray();
        foreach (var entry in entries)
        {
            writer.WriteStartObject();
            writer.WriteString("pluginId", entry.PluginId.Value);
            writer.WriteString("packageVersion", entry.PackageVersion.ToString());
            writer.WriteString("contentDigest", entry.ContentDigest);
            writer.WritePropertyName("configuration");
            if (entry.Configuration.Json is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteRawValue(entry.Configuration.Json, skipInputValidation: false);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }
}
