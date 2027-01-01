namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

public sealed class ConfigurationPluginOptions
{
    public const string SectionName = "Plugins";

    public string Directory { get; set; } = "plugins";
}
