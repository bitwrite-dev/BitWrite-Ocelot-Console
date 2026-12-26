using Microsoft.AspNetCore.Http;

namespace BitWrite.OcelotConsole.Plugin.Consumers;

/// <summary>Provides access to the Consumer identity resolved for the current request branch.</summary>
public static class ConsumerContextExtensions
{
    private static readonly object ContextItemKey = new();

    /// <summary>Gets the resolved Consumer context, or null when it is unavailable.</summary>
    public static ConsumerContext? GetConsumerContext(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Items.TryGetValue(ContextItemKey, out var value)
            ? value as ConsumerContext
            : null;
    }

    internal static void SetConsumerContext(this HttpContext context, ConsumerContext consumerContext) =>
        context.Items[ContextItemKey] = consumerContext;
}
