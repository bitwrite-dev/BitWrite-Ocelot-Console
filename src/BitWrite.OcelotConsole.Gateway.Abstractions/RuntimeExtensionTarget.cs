namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Identifies whether a Runtime extension applies globally or to one Route.
/// </summary>
public enum RuntimeExtensionTarget
{
    /// <summary>
    /// The extension applies to every Route.
    /// </summary>
    Global = 0,

    /// <summary>
    /// The extension applies to one Route.
    /// </summary>
    Route = 1,
}
