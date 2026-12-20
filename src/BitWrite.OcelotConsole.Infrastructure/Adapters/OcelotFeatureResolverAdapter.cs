using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Infrastructure.Adapters;

/// <summary>
/// Adapter that implements IOcelotFeatureResolver using Domain.OcelotFeatureResolver.
/// </summary>
public class OcelotFeatureResolverAdapter : IOcelotFeatureResolver
{
    private readonly OcelotFeatureResolver _domainResolver;

    public OcelotFeatureResolverAdapter(OcelotFeatureResolver domainResolver)
    {
        _domainResolver = domainResolver;
    }

    public bool IsFeatureSupported(string featureKey, OcelotVersion ocelotVersion)
    {
        return _domainResolver.IsFeatureSupported(featureKey, ocelotVersion);
    }

    public IReadOnlyList<OcelotFeatureKey> GetSupportedFeatures(OcelotVersion ocelotVersion)
    {
        return _domainResolver.GetSupportedFeatures(ocelotVersion);
    }

    public IReadOnlyList<OcelotFeatureKey> ResolveEffectiveFeatures(OcelotVersion ocelotVersion)
    {
        return _domainResolver.ResolveEffectiveFeatures(ocelotVersion);
    }
}
