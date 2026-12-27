namespace BitWrite.OcelotConsole.Plugin.Consumers;

/// <summary>The source used to resolve a request's Consumer identity.</summary>
public enum ConsumerIdentitySource
{
    /// <summary>The identity was read from an HTTP request header.</summary>
    Header,

    /// <summary>The identity was read from an authenticated claim.</summary>
    Claim,
}

/// <summary>Immutable Consumer identity resolved for one Gateway request branch.</summary>
/// <remarks>This identifies the Consumer; it does not authenticate the caller or grant authorization.</remarks>
public sealed record ConsumerContext
{
    internal ConsumerContext(string consumerId, ConsumerIdentitySource source)
    {
        ConsumerId = consumerId;
        Source = source;
    }

    /// <summary>The resolved, normalized Consumer identifier.</summary>
    public string ConsumerId { get; }

    /// <summary>The source from which the identifier was resolved.</summary>
    public ConsumerIdentitySource Source { get; }
}
