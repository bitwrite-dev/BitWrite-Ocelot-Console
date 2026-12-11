using BitWrite.OcelotConsole.Application.UseCases.Plugin;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// Provides one immutable, revision-consistent configuration capture.
/// </summary>
/// <remarks>
/// Implements the provider side of the PE-04.06
/// <see cref="PluginExecutionConfigurationCapture"/> contract: read revision R0,
/// load every record, read R1, accept only when R0 equals R1, retry a bounded
/// number of times, and fail with <see cref="ConfigurationRevisionChangedException"/>
/// otherwise.
/// </remarks>
public interface IPluginExecutionConfigurationCaptureProvider
{
    /// <summary>
    /// Captures the current configuration at one committed revision.
    /// </summary>
    /// <exception cref="ConfigurationRevisionChangedException">
    /// The configuration kept changing during the bounded capture attempts.
    /// </exception>
    Task<PluginExecutionConfigurationCapture> CaptureAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Raised when a consistent configuration capture could not be obtained.
/// </summary>
public sealed class ConfigurationRevisionChangedException : Exception
{
    /// <summary>The stable failure code.</summary>
    public const string Code = "CONFIGURATION_REVISION_CHANGED";

    public ConfigurationRevisionChangedException(int attempts)
        : base(
            $"{Code}: the configuration changed during {attempts} capture attempt(s); " +
            "no consistent revision could be captured.")
    {
        Attempts = attempts;
    }

    /// <summary>How many capture attempts were made.</summary>
    public int Attempts { get; }
}
