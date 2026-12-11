using BitWrite.OcelotConsole.Domain.Exceptions;

namespace BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;

/// <summary>
/// The committed revision of the Snapshot-affecting configuration.
/// </summary>
/// <remarks>
/// One revision is shared, per environment, by every configuration mutation
/// (Routes, Services, GlobalConfiguration, Plugins, bindings, activation and
/// ordering). A capture is consistent only when the revision read before and
/// after loading the data is the same.
/// </remarks>
public record ConfigurationRevision : ValueObject
{
    private ConfigurationRevision(long value) => Value = value;

    /// <summary>The monotonic revision number.</summary>
    public long Value { get; init; }

    /// <summary>The revision of a configuration that has never been written.</summary>
    public static ConfigurationRevision Initial { get; } = new(0);

    /// <summary>
    /// Creates a revision from a stored value.
    /// </summary>
    /// <exception cref="DomainException"><paramref name="value"/> is negative.</exception>
    public static ConfigurationRevision From(long value)
    {
        if (value < 0)
            throw new DomainException("A configuration revision cannot be negative", "INVALID_CONFIGURATION_REVISION");

        return new ConfigurationRevision(value);
    }

    /// <summary>The next revision.</summary>
    public ConfigurationRevision Next() => new(Value + 1);

    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
