namespace BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

/// <summary>
/// The severity of a Plugin diagnostic.
/// </summary>
public enum DiagnosticSeverity
{
    /// <summary>
    /// Informational context that does not prevent activation.
    /// </summary>
    Info = 0,

    /// <summary>
    /// A condition that should be reviewed but does not prevent activation.
    /// </summary>
    Warning = 1,

    /// <summary>
    /// A condition that prevents the operation from succeeding.
    /// </summary>
    Error = 2,
}
