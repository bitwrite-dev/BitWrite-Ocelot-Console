using System.Text.Json;
using System.Text.Json.Serialization;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Runtime;

public sealed record GatewayPluginProjection(
    string PluginId,
    string PackagePresence,
    string Registration,
    string Initialization,
    string Compatibility,
    string Health,
    string Active,
    IReadOnlyList<string> ActiveRouteKeys,
    IReadOnlyList<string> DiagnosticCodes);

public sealed record GatewayInventoryProjection(
    string? EnvironmentId,
    string? PublicationId,
    string? SnapshotId,
    string? SnapshotVersion,
    string Outcome,
    DateTimeOffset CollectedAtUtc,
    IReadOnlyList<GatewayPluginProjection> Plugins)
{
    private static readonly JsonSerializerOptions GatewayJson = new(JsonSerializerDefaults.Web)
    {
        Converters =
        {
            new JsonStringEnumConverter(),
            new PluginIdJsonConverter(),
            new SemanticVersionJsonConverter(),
        },
    };

    public static GatewayInventoryProjection FromSnapshot(RuntimePluginInventorySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return new GatewayInventoryProjection(
            snapshot.EnvironmentId,
            snapshot.PublicationId,
            snapshot.SnapshotId,
            snapshot.SnapshotVersion,
            snapshot.Outcome.ToString(),
            snapshot.CollectedAtUtc,
            snapshot.Plugins.Select(plugin => new GatewayPluginProjection(
                plugin.PluginId.Value,
                plugin.Installation == RuntimeInstallationEvidence.HostDeclared
                    ? "Installed"
                    : "Unknown",
                plugin.Registration.ToString(),
                plugin.Initialization.ToString(),
                plugin.Compatibility.ToString(),
                plugin.Health.ToString(),
                plugin.Active.ToString(),
                plugin.ActiveRouteKeys.ToArray(),
                plugin.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray()))
                .ToArray());
    }

    public static bool TryParse(
        string? json,
        out GatewayInventoryProjection? projection)
    {
        projection = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            projection = JsonSerializer.Deserialize<GatewayInventoryProjection>(json, GatewayJson);
            return projection is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool TryCreate(
        string json,
        out string? projectionJson)
    {
        projectionJson = null;

        try
        {
            var snapshot = JsonSerializer.Deserialize<RuntimePluginInventorySnapshot>(
                json,
                GatewayJson);
            if (snapshot is null)
            {
                return false;
            }

            projectionJson = JsonSerializer.Serialize(FromSnapshot(snapshot), GatewayJson);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private sealed class PluginIdJsonConverter : JsonConverter<PluginId>
    {
        public override PluginId Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options) =>
            PluginId.Create(reader.GetString()!);

        public override void Write(
            Utf8JsonWriter writer,
            PluginId value,
            JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }

    private sealed class SemanticVersionJsonConverter : JsonConverter<SemanticVersion>
    {
        public override SemanticVersion Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options) =>
            SemanticVersion.Parse(reader.GetString()!);

        public override void Write(
            Utf8JsonWriter writer,
            SemanticVersion value,
            JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
