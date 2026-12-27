using System.Collections.ObjectModel;
using Microsoft.AspNetCore.Http;

namespace BitWrite.OcelotConsole.Plugin.Consumers;

/// <summary>Provides access to the Consumer identity resolved for the current request branch.</summary>
public static class ConsumerContextExtensions
{
    /// <summary>The stable request-item key used to expose Consumer data to independent Runtime Plugins.</summary>
    public const string ContextItemKey = "BitWrite.ConsumerContext";

    /// <summary>Gets the resolved Consumer context, or null when it is unavailable.</summary>
    public static ConsumerContext? GetConsumerContext(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Items.TryGetValue(ContextItemKey, out var value) ||
            value is not IReadOnlyDictionary<string, string> data ||
            !data.TryGetValue("consumerId", out var consumerId) ||
            !data.TryGetValue("source", out var source) ||
            !Enum.TryParse<ConsumerIdentitySource>(source, out var identitySource))
        {
            return null;
        }

        return new ConsumerContext(consumerId, identitySource);
    }

    internal static void SetConsumerContext(this HttpContext context, ConsumerContext consumerContext)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(consumerContext);

        IReadOnlyDictionary<string, string> data = new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["consumerId"] = consumerContext.ConsumerId,
                ["source"] = consumerContext.Source.ToString(),
            });

        context.Items[ContextItemKey] = data;
    }
}
