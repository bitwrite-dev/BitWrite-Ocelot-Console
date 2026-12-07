using System.Globalization;
using System.Text.Json;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Services;

/// <summary>
/// Reads Gateway-reported inventory fields from the existing Gateway hash.
/// </summary>
public sealed class GatewayInventoryReadService : IGatewayInventoryReadService
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(90);

    private readonly IDatabase _database;

    public GatewayInventoryReadService(IConnectionMultiplexer connectionMultiplexer)
    {
        ArgumentNullException.ThrowIfNull(connectionMultiplexer);
        _database = connectionMultiplexer.GetDatabase();
    }

    public async Task<GatewayInventoryReadModel?> GetAsync(
        GatewayId gatewayId,
        CancellationToken cancellationToken)
    {
        var entries = await _database.HashGetAllAsync(RedisKeyHelper.Gateway(gatewayId));
        if (entries.Length == 0)
        {
            return null;
        }

        var fields = entries.ToDictionary(
            entry => entry.Name.ToString(),
            entry => entry.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);

        var lastHeartbeat = ParseTimestamp(Read(fields, "LastHeartbeat"));
        var collectedAt = ParseTimestamp(Read(fields, "LastInventoryCollectedAtUtc"));
        var acceptedAt = ParseUnix(Read(fields, "LastInventoryAcceptedAtUnixMs"));
        var latestObservation = acceptedAt ?? collectedAt ?? lastHeartbeat;
        var isStale = latestObservation is null ||
                      DateTimeOffset.UtcNow - latestObservation.Value > StaleAfter;

        return new GatewayInventoryReadModel(
            gatewayId,
            Read(fields, "ProtocolMode") ?? "Legacy",
            Read(fields, "LastCollectionOutcome"),
            ParseLong(Read(fields, "LastInventorySequence")),
            Read(fields, "LastReportId"),
            collectedAt,
            acceptedAt,
            lastHeartbeat,
            isStale,
            ParseJson(Read(fields, "LastAcceptedInventory")),
            ParseJson(Read(fields, "LastCompleteInventory")),
            ParseJson(Read(fields, "LastCollectionAttempt")),
            ReadDiagnosticCodes(ParseJson(Read(fields, "LastCollectionAttempt"))));
    }

    private static string? Read(IReadOnlyDictionary<string, string> fields, string name) =>
        fields.TryGetValue(name, out var value) && !string.IsNullOrEmpty(value)
            ? value
            : null;

    private static DateTimeOffset? ParseTimestamp(string? value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;

    private static DateTimeOffset? ParseUnix(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
        parsed > 0
            ? DateTimeOffset.FromUnixTimeSeconds(parsed)
            : null;

    private static long? ParseLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static JsonElement? ParseJson(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(value).RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> ReadDiagnosticCodes(JsonElement? attempt)
    {
        if (attempt is null ||
            !attempt.Value.TryGetProperty("diagnosticCodes", out var codes) ||
            codes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return codes.EnumerateArray()
            .Where(code => code.ValueKind == JsonValueKind.String)
            .Select(code => code.GetString()!)
            .ToArray();
    }
}
