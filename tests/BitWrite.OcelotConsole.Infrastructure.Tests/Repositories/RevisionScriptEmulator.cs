using Moq;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

/// <summary>
/// Emulates the revision-tracked Lua scripts of <c>RedisRepositoryBase</c> for
/// mocked Redis fixtures.
/// </summary>
/// <remarks>
/// The real atomicity guarantee is proven against a real Redis in
/// <see cref="ConfigurationRevisionIntegrationTests"/>. This emulator exists so
/// the mocked repository tests keep observing the same stored data and revision
/// their assertions expect.
/// </remarks>
internal static class RevisionScriptEmulator
{
    public static void Setup(
        Mock<IDatabase> database,
        Dictionary<string, HashEntry[]> hashes,
        Dictionary<string, string> strings)
    {
        database.Setup(d => d.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.IsAny<RedisKey[]>(),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .Returns<string, RedisKey[], RedisValue[], CommandFlags>((script, keys, values, _) =>
            {
                if (script.Contains("cjson.decode", StringComparison.Ordinal))
                {
                    var current = strings.TryGetValue(keys[0].ToString()!, out var raw)
                        ? System.Text.Json.JsonDocument.Parse(raw).RootElement
                            .GetProperty("revision").GetInt64()
                        : 1;
                    if (current != long.Parse(values[0].ToString()))
                    {
                        return Task.FromResult(RedisResult.Create((RedisValue)0L));
                    }

                    strings[keys[0].ToString()!] = values[1].ToString()!;
                    if (values[2].ToString() == "1")
                    {
                        Bump(strings, keys[1]);
                    }

                    return Task.FromResult(RedisResult.Create((RedisValue)1L));
                }

                if (script.Contains("HSET", StringComparison.Ordinal))
                {
                    ApplyHash(hashes, keys[0], values);
                    Bump(strings, keys[1]);
                }
                else if (script.Contains("DEL", StringComparison.Ordinal))
                {
                    var removed =
                        hashes.Remove(keys[0].ToString()!) |
                        strings.Remove(keys[0].ToString()!);
                    if (removed)
                    {
                        Bump(strings, keys[1]);
                    }
                }
                else if (script.Contains("GET", StringComparison.Ordinal))
                {
                    var current = strings.TryGetValue(keys[0].ToString()!, out var existing)
                        ? existing
                        : "0";

                    if (current == values[0].ToString())
                    {
                        strings[keys[1].ToString()!] = values[0].ToString()!;
                        return Task.FromResult(RedisResult.Create((RedisValue)1L));
                    }

                    return Task.FromResult(RedisResult.Create((RedisValue)0L));
                }
                else
                {
                    strings[keys[0].ToString()!] = values[0].ToString()!;
                    Bump(strings, keys[1]);
                }

                return Task.FromResult(RedisResult.Create((RedisValue)1L));
            });
    }

    private static void ApplyHash(
        Dictionary<string, HashEntry[]> hashes,
        RedisKey key,
        RedisValue[] values)
    {
        var name = key.ToString()!;
        var entries = hashes.TryGetValue(name, out var current)
            ? current.ToList()
            : [];

        for (var index = 0; index + 1 < values.Length; index += 2)
        {
            var entry = new HashEntry(values[index], values[index + 1]);
            var existing = entries.FindIndex(item => item.Name == entry.Name);
            if (existing >= 0)
            {
                entries[existing] = entry;
            }
            else
            {
                entries.Add(entry);
            }
        }

        hashes[name] = entries.ToArray();
    }

    private static void Bump(Dictionary<string, string> strings, RedisKey revisionKey)
    {
        var name = revisionKey.ToString()!;
        var current =
            strings.TryGetValue(name, out var value) &&
            long.TryParse(value, out var parsed)
                ? parsed
                : 0;

        strings[name] = (current + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
