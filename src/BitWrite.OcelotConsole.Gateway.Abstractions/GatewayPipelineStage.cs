namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// An approved additive Gateway pipeline extension point.
/// </summary>
/// <remarks>
/// These stages map to supported Ocelot 18 pre-hooks. The contract deliberately
/// excludes arbitrary internal middleware insertion and replacement of Ocelot
/// authentication or authorization middleware. The host adapter validates that
/// each stage remains supported by the selected Ocelot version.
/// </remarks>
public enum GatewayPipelineStage
{
    /// <summary>
    /// No stage is selected. This is not a valid stage.
    /// </summary>
    Unspecified = 0,

    /// <summary>
    /// Runs before Ocelot error handling.
    /// </summary>
    PreErrorResponder = 1,

    /// <summary>
    /// Runs before Ocelot authentication.
    /// </summary>
    PreAuthentication = 2,

    /// <summary>
    /// Runs before Ocelot authorization.
    /// </summary>
    PreAuthorization = 3,

    /// <summary>
    /// Runs before Ocelot builds the downstream query string.
    /// </summary>
    PreQueryStringBuilder = 4,
}
