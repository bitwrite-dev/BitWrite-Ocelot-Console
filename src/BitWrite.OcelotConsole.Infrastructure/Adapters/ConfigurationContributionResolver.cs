using System.Text.Json;
using System.Text.Json.Nodes;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Infrastructure.Adapters;

internal sealed record ConfigurationContributionSource(
    string PluginId,
    string CapabilityId,
    int Sequence,
    ConfigurationContribution Contribution);

internal static class ConfigurationContributionResolver
{
    public static IReadOnlyList<ConfigurationContribution> Resolve(
        IEnumerable<ConfigurationContributionSource> sources)
    {
        var resolved = new List<ConfigurationContribution>();

        foreach (var group in sources
            .OrderBy(source => source.Contribution.Key.Value, StringComparer.Ordinal)
            .ThenBy(source => source.PluginId, StringComparer.Ordinal)
            .ThenBy(source => source.CapabilityId, StringComparer.Ordinal)
            .ThenBy(source => source.Sequence)
            .GroupBy(source => source.Contribution.Key.Value, StringComparer.Ordinal))
        {
            var ordered = group.ToList();
            var value = ordered[0].Contribution.Value;

            for (var index = 1; index < ordered.Count; index++)
            {
                value = Merge(ordered, value, ordered[index]);
            }

            resolved.Add(ordered[^1].Contribution with { Value = value });
        }

        return resolved;
    }

    private static JsonElement Merge(
        IReadOnlyList<ConfigurationContributionSource> group,
        JsonElement current,
        ConfigurationContributionSource incomingSource)
    {
        var incoming = incomingSource.Contribution;
        var key = incoming.Key.Value;

        if (incoming.MergeBehavior == ConfigurationMergeBehavior.Replace)
        {
            if (JsonElement.DeepEquals(current, incoming.Value))
            {
                return current;
            }

            throw Conflict(key, path: null, group);
        }

        if (current.ValueKind != JsonValueKind.Object ||
            incoming.Value.ValueKind != JsonValueKind.Object)
        {
            throw Conflict(key, path: null, group);
        }

        var merged = JsonNode.Parse(current.GetRawText())!.AsObject();
        MergeObject(merged, incoming.Value, path: null, key, group);
        return JsonSerializer.SerializeToElement(merged);
    }

    private static void MergeObject(
        JsonObject target,
        JsonElement incoming,
        string? path,
        string key,
        IReadOnlyList<ConfigurationContributionSource> group)
    {
        foreach (var property in incoming.EnumerateObject())
        {
            var propertyPath = string.IsNullOrEmpty(path)
                ? property.Name
                : $"{path}.{property.Name}";
            var incomingNode = JsonNode.Parse(property.Value.GetRawText());

            if (!target.TryGetPropertyValue(property.Name, out var existingNode))
            {
                target[property.Name] = incomingNode;
                continue;
            }

            if (existingNode is JsonObject existingObject &&
                incomingNode is JsonObject incomingObject)
            {
                MergeObject(existingObject, property.Value, propertyPath, key, group);
                continue;
            }

            if (!JsonNode.DeepEquals(existingNode, incomingNode))
            {
                throw Conflict(key, propertyPath, group);
            }
        }
    }

    private static InvalidOperationException Conflict(
        string key,
        string? path,
        IReadOnlyList<ConfigurationContributionSource> group)
    {
        var sources = string.Join(
            ", ",
            group.Select(source =>
                $"plugin '{source.PluginId}' capability '{source.CapabilityId}'"));
        var location = string.IsNullOrEmpty(path) ? string.Empty : $" at '{path}'";

        return new InvalidOperationException(
            $"{PluginDiagnosticCodes.ConfigurationContributionConflict}: " +
            $"Configuration contribution conflict for key '{key}'{location} between {sources}.");
    }
}
