using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Application.Interfaces;

public interface IOcelotFeatureResolver
{
    bool IsFeatureSupported(string featureKey, OcelotVersion ocelotVersion);
    IReadOnlyList<OcelotFeatureKey> GetSupportedFeatures(OcelotVersion ocelotVersion);
    IReadOnlyList<OcelotFeatureKey> ResolveEffectiveFeatures(OcelotVersion ocelotVersion);
}
