using System.Globalization;
using System.Text;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

/// <summary>
/// Redis implementation of atomic Gateway registration session state.
/// </summary>
/// <remarks>
/// All state lives on the existing Gateway hash. Lua scripts use Redis TIME for
/// lease decisions, so Gateway clocks are never authoritative. Redis Cluster is
/// not supported because scripts touch the Gateway hash and its nonce key.
/// </remarks>
public sealed class RedisGatewaySessionRepository : IGatewaySessionRepository
{
    private const string InitializeScript = @"
redis.call('HSETNX', KEYS[1], 'ProtocolMode', 'Legacy')
redis.call('HSETNX', KEYS[1], 'RegistrationGeneration', '1')
redis.call('HSETNX', KEYS[1], 'SessionToken', '0')
redis.call('SADD', KEYS[2], ARGV[1])
return 1";

    private const string RegisterSecretScript = @"
if redis.call('EXISTS', KEYS[1]) == 0 then return 'NOT_FOUND' end
local existing = redis.call('HGET', KEYS[1], 'BootstrapFingerprint')
if existing and existing ~= '' and ARGV[2] ~= '1' then return 'ALREADY_CONFLICT' end
redis.call('HSET', KEYS[1], 'BootstrapFingerprint', ARGV[1])
if existing and existing ~= '' and ARGV[2] == '1' then
  redis.call('HDEL', KEYS[1], 'ActiveSessionId', 'LeaseExpiresAtUnixSeconds')
end
return 'OK'";

    private const string RevokeSecretScript = @"
if redis.call('EXISTS', KEYS[1]) == 0 then return 'NOT_FOUND' end
redis.call('HDEL', KEYS[1], 'BootstrapFingerprint', 'ActiveSessionId', 'LeaseExpiresAtUnixSeconds')
return 'OK'";

    private const string AcquireScript = @"
if redis.call('EXISTS', KEYS[1]) == 0 then return 'NOT_FOUND' end
local now = tonumber(redis.call('TIME')[1])
local generation = tonumber(redis.call('HGET', KEYS[1], 'RegistrationGeneration') or '1')
local fingerprint = redis.call('HGET', KEYS[1], 'BootstrapFingerprint')
if not fingerprint or fingerprint == '' then return 'NO_SECRET_CONFLICT' end
if fingerprint ~= ARGV[1] then return 'SECRET_CONFLICT' end
if generation ~= tonumber(ARGV[2]) then return 'GENERATION_CONFLICT|' .. generation end
local replay = redis.call('GET', KEYS[2])
if replay then
  local parts = {}
  for part in string.gmatch(replay, '([^|]+)') do parts[#parts + 1] = part end
  local active = redis.call('HGET', KEYS[1], 'ActiveSessionId')
  local token = redis.call('HGET', KEYS[1], 'SessionToken') or '0'
  if parts[1] == active and parts[2] == token and tonumber(parts[3]) > now then
    return 'OK|' .. parts[1] .. '|' .. parts[2] .. '|' .. generation .. '|' .. parts[3]
  end
  return 'INACTIVE_CONFLICT'
end
local active = redis.call('HGET', KEYS[1], 'ActiveSessionId')
local lease = tonumber(redis.call('HGET', KEYS[1], 'LeaseExpiresAtUnixSeconds') or '0')
if active and active ~= '' and lease > now then return 'ALREADY_CONFLICT' end
local token = tonumber(redis.call('HGET', KEYS[1], 'SessionToken') or '0') + 1
local expires = now + tonumber(ARGV[4])
redis.call('HSET', KEYS[1], 'ActiveSessionId', ARGV[3], 'SessionToken', token,
  'LeaseExpiresAtUnixSeconds', expires, 'ProtocolMode', 'SessionAware')
redis.call('PSETEX', KEYS[2], ARGV[5], ARGV[3] .. '|' .. token .. '|' .. expires)
return 'OK|' .. ARGV[3] .. '|' .. token .. '|' .. generation .. '|' .. expires";

    private const string HeartbeatScript = @"
if redis.call('EXISTS', KEYS[1]) == 0 then return 'NOT_FOUND' end
local now = tonumber(redis.call('TIME')[1])
local mode = redis.call('HGET', KEYS[1], 'ProtocolMode') or 'Legacy'
local generation = tonumber(redis.call('HGET', KEYS[1], 'RegistrationGeneration') or '1')
local previous = redis.call('HGET', KEYS[1], 'Status') or 'Disconnected'
if mode == 'SessionAware' then
  if ARGV[2] == '' then return 'PROTOCOL_CONFLICT' end
  if tonumber(ARGV[2]) ~= generation then return 'GENERATION_CONFLICT|' .. generation end
  local active = redis.call('HGET', KEYS[1], 'ActiveSessionId')
  local token = redis.call('HGET', KEYS[1], 'SessionToken') or '0'
  local lease = tonumber(redis.call('HGET', KEYS[1], 'LeaseExpiresAtUnixSeconds') or '0')
  if ARGV[3] ~= active or ARGV[4] ~= token or lease <= now then return 'SESSION_CONFLICT' end
  local expires = now + tonumber(ARGV[13])
  redis.call('HSET', KEYS[1], 'Status', ARGV[1], 'UpdatedAt', ARGV[5],
    'LastHeartbeat', ARGV[5], 'LeaseExpiresAtUnixSeconds', expires)
  local accepted = 'NO_INVENTORY'
  local reportId = ''
  if ARGV[6] ~= '' then
    reportId = generation .. ':' .. ARGV[3] .. ':' .. ARGV[8]
    if ARGV[11] == '1' then
      redis.call('HSET', KEYS[1], 'LastCollectionAttempt', ARGV[10],
        'LastCollectionOutcome', 'Invalid', 'LastReportId', reportId)
      accepted = 'INVALID'
    else
      local stream = redis.call('HGET', KEYS[1], 'InventorySessionId') or ''
      local lastSequence = tonumber(redis.call('HGET', KEYS[1], 'LastInventorySequence') or '0')
      local canAccept = 0
      if stream ~= ARGV[3] then canAccept = 1
      elseif tonumber(ARGV[8]) > lastSequence then canAccept = 1 end
      if canAccept == 1 then
        redis.call('HSET', KEYS[1], 'LastInventorySequence', ARGV[8],
          'InventorySessionId', ARGV[3], 'LastReportId', reportId,
          'LastCollectionOutcome', ARGV[7], 'LastInventoryCollectedAtUtc', ARGV[9],
          'LastInventoryAcceptedAtUnixSeconds', now, 'LastCollectionAttempt', ARGV[10])
        if ARGV[7] == 'Complete' then
          redis.call('HSET', KEYS[1], 'LastAcceptedInventory', ARGV[6],
            'LastCompleteInventory', ARGV[6])
          if ARGV[12] ~= '' then
            redis.call('HSET', KEYS[1], 'LastInventoryProjection', ARGV[12],
              'LastCompleteInventoryProjection', ARGV[12])
          end
        elseif ARGV[7] == 'Partial' then
          redis.call('HSET', KEYS[1], 'LastAcceptedInventory', ARGV[6])
          if ARGV[12] ~= '' then
            redis.call('HSET', KEYS[1], 'LastInventoryProjection', ARGV[12])
          end
        end
        accepted = 'ACCEPTED'
      else
        redis.call('HSET', KEYS[1], 'LastCollectionAttempt', ARGV[10])
        accepted = 'IGNORED'
      end
    end
  end
  return 'OK|' .. mode .. '|' .. expires .. '|' .. previous .. '|' .. accepted .. '|' .. reportId
end
if ARGV[2] ~= '' then return 'PROTOCOL_CONFLICT' end
redis.call('HSET', KEYS[1], 'Status', ARGV[1], 'UpdatedAt', ARGV[5], 'LastHeartbeat', ARGV[5])
return 'OK|' .. mode .. '||' .. previous";
    private readonly IDatabase _database;

    public RedisGatewaySessionRepository(IConnectionMultiplexer connectionMultiplexer)
    {
        ArgumentNullException.ThrowIfNull(connectionMultiplexer);
        _database = connectionMultiplexer.GetDatabase();
    }

    public async Task InitializeRegistrationAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken)
    {
        _ = await ExecuteAsync(
            InitializeScript,
            [
                GatewayKey(gatewayId, gatewayNodeId),
                RedisKeyHelper.GatewayNodesIndex(gatewayId),
            ],
            [gatewayNodeId.Value.ToString()],
            cancellationToken);
    }

    public async Task<IReadOnlyList<GatewayNodeId>> GetNodeIdsAsync(
        GatewayId gatewayId,
        CancellationToken cancellationToken)
    {
        var ids = await _database.SetMembersAsync(RedisKeyHelper.GatewayNodesIndex(gatewayId));
        return ids
            .Select(id => GatewayNodeId.From(id.ToString()))
            .ToArray();
    }

    public async Task RemoveNodeAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken)
    {
        await _database.KeyDeleteAsync(RedisKeyHelper.GatewayNode(gatewayId, gatewayNodeId));
        await _database.SetRemoveAsync(
            RedisKeyHelper.GatewayNodesIndex(gatewayId),
            gatewayNodeId.Value.ToString());
    }

    public async Task<GatewaySessionState?> GetAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken)
    {
        var values = await _database.HashGetAllAsync(GatewayKey(gatewayId, gatewayNodeId));
        if (values.Length == 0)
        {
            return null;
        }

        var fields = values.ToDictionary(
            entry => entry.Name.ToString(),
            entry => entry.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);

        return new GatewaySessionState(
            gatewayId,
            gatewayNodeId,
            ParseMode(Read(fields, "ProtocolMode")),
            ParseLong(Read(fields, "RegistrationGeneration"), 1),
            NullIfEmpty(Read(fields, "ActiveSessionId")),
            ParseLong(Read(fields, "SessionToken"), 0),
            ParseUnix(Read(fields, "LeaseExpiresAtUnixSeconds")),
            NullIfEmpty(Read(fields, "BootstrapFingerprint")));
    }

    public async Task<bool> RegisterSecretAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        string fingerprint,
        bool rotate,
        CancellationToken cancellationToken)
    {
        var result = await ExecuteAsync(
            RegisterSecretScript,
            [GatewayKey(gatewayId, gatewayNodeId)],
            [fingerprint, rotate ? "1" : "0"],
            cancellationToken);

        return result.StartsWith("OK", StringComparison.Ordinal);
    }

    public async Task<bool> RevokeSecretAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken)
    {
        var result = await ExecuteAsync(
            RevokeSecretScript,
            [GatewayKey(gatewayId, gatewayNodeId)],
            [],
            cancellationToken);

        return result.StartsWith("OK", StringComparison.Ordinal);
    }

    public async Task<GatewaySessionAcquisitionResult> AcquireSessionAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        string fingerprint,
        long registrationGeneration,
        string nonce,
        string sessionId,
        CancellationToken cancellationToken)
    {
        var nonceKey = $"ocelot:gateway:sessionnonce:{gatewayId.Value}:{registrationGeneration}:{nonce}";

        var result = await ExecuteAsync(
            AcquireScript,
            [GatewayKey(gatewayId, gatewayNodeId), nonceKey],
            [
                fingerprint,
                registrationGeneration.ToString(CultureInfo.InvariantCulture),
                sessionId,
                GatewayObservationPolicy.SessionLeaseSeconds.ToString(CultureInfo.InvariantCulture),
                (GatewayObservationPolicy.NonceRetentionSeconds * 1000L)
                    .ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken);

        var parts = result.Split('|');

        if (parts[0] == "OK" && parts.Length >= 5)
        {
            return new GatewaySessionAcquisitionResult(
                true,
                parts[1],
                ParseLong(parts[2], 0),
                ParseLong(parts[3], registrationGeneration),
                ParseUnix(parts[4]),
                GatewayProtocolMode.SessionAware,
                null);
        }

        if (parts[0] == "GENERATION_CONFLICT")
        {
            return new GatewaySessionAcquisitionResult(
                false, null, 0, ParseLong(parts[1], registrationGeneration), null,
                GatewayProtocolMode.Legacy, "GATEWAY_GENERATION_CONFLICT");
        }

        return new GatewaySessionAcquisitionResult(
            false,
            null,
            0,
            registrationGeneration,
            null,
            GatewayProtocolMode.Legacy,
            parts[0] switch
            {
                "ALREADY_CONFLICT" => "GATEWAY_SESSION_ALREADY_ACTIVE",
                "INACTIVE_CONFLICT" => "GATEWAY_SESSION_NOT_ACTIVE_CONFLICT",
                "SECRET_CONFLICT" => "GATEWAY_BOOTSTRAP_SECRET_INVALID",
                "NO_SECRET_CONFLICT" => "GATEWAY_BOOTSTRAP_SECRET_MISSING",
                "NOT_FOUND" => "GATEWAY_NOT_FOUND",
                _ => "GATEWAY_SESSION_CONFLICT",
            });
    }

    public Task<GatewayHeartbeatResult> RecordHeartbeatAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        string status,
        long? registrationGeneration,
        string? sessionId,
        long? sessionToken,
        CancellationToken cancellationToken) =>
        RecordHeartbeatAsync(
            gatewayId,
            gatewayNodeId,
            status,
            registrationGeneration,
            sessionId,
            sessionToken,
            null,
            false,
            cancellationToken);

    public async Task<GatewayHeartbeatResult> RecordHeartbeatAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        string status,
        long? registrationGeneration,
        string? sessionId,
        long? sessionToken,
        GatewayInventoryReport? inventory,
        bool inventoryInvalid,
        CancellationToken cancellationToken)
    {
        var timestamp = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var attempt = inventory is null
            ? string.Empty
            : System.Text.Json.JsonSerializer.Serialize(new
            {
                reportId = $"{registrationGeneration}:{sessionId}:{inventory.Sequence}",
                outcome = inventoryInvalid ? "Invalid" : inventory.Outcome,
                sequence = inventory.Sequence,
                collectedAtUtc = inventory.CollectedAtUtc,
                diagnosticCodes = inventory.DiagnosticCodes,
            });
        var values = new[]
        {
            status,
            registrationGeneration?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            sessionId ?? string.Empty,
            sessionToken?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            timestamp,
            inventory?.Json ?? string.Empty,
            inventory?.Outcome ?? string.Empty,
            inventory?.Sequence.ToString(CultureInfo.InvariantCulture) ?? "0",
            inventory?.CollectedAtUtc.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            attempt,
            inventoryInvalid ? "1" : "0",
            inventory?.ProjectionJson ?? string.Empty,
            GatewayObservationPolicy.SessionLeaseSeconds.ToString(CultureInfo.InvariantCulture),
        };

        var result = await ExecuteAsync(
            HeartbeatScript,
            [GatewayKey(gatewayId, gatewayNodeId)],
            values.Select(static value => (RedisValue)value).ToArray(),
            cancellationToken);

        var parts = result.Split('|');

        if (parts[0] == "OK")
        {
            var mode = parts.Length > 1 && parts[1] == "SessionAware"
                ? GatewayProtocolMode.SessionAware
                : GatewayProtocolMode.Legacy;

            return new GatewayHeartbeatResult(
                true,
                mode,
                parts.Length > 2 ? ParseUnix(parts[2]) : null,
                null,
                parts.Length > 3 ? ParseStatus(parts[3]) : null);
        }

        return new GatewayHeartbeatResult(
            false,
            GatewayProtocolMode.Legacy,
            null,
            parts[0] switch
            {
                "PROTOCOL_CONFLICT" => "GATEWAY_PROTOCOL_MODE_ALREADY_SESSION_AWARE",
                "GENERATION_CONFLICT" => "GATEWAY_GENERATION_CONFLICT",
                "SESSION_CONFLICT" => "GATEWAY_SESSION_NOT_ACTIVE_CONFLICT",
                "NOT_FOUND" => "GATEWAY_NOT_FOUND",
                _ => "GATEWAY_HEARTBEAT_CONFLICT",
            });
    }

    private async Task<string> ExecuteAsync(
        string script,
        RedisKey[] keys,
        RedisValue[] values,
        CancellationToken cancellationToken)
    {
        var result = await _database.ScriptEvaluateAsync(script, keys, values)
            .ConfigureAwait(false);

        return result.IsNull ? string.Empty : result.ToString()!;
    }

    private static string GatewayKey(GatewayId gatewayId, GatewayNodeId gatewayNodeId) =>
        RedisKeyHelper.GatewayNode(gatewayId, gatewayNodeId);

    private static GatewayProtocolMode ParseMode(string? value) =>
        string.Equals(value, "SessionAware", StringComparison.OrdinalIgnoreCase)
            ? GatewayProtocolMode.SessionAware
            : GatewayProtocolMode.Legacy;

    private static long ParseLong(string? value, long fallback) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static DateTimeOffset? ParseUnix(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
        parsed > 0
            ? DateTimeOffset.FromUnixTimeSeconds(parsed)
            : null;

    private static RuntimeStatus? ParseStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !RuntimeStatus.TryParse(value, out var status))
        {
            return null;
        }

        return status;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrEmpty(value) ? null : value;

    private static string? Read(
        IReadOnlyDictionary<string, string> fields,
        string name) =>
        fields.TryGetValue(name, out var value) ? value : null;
}
