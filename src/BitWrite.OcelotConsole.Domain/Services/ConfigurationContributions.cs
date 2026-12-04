namespace BitWrite.OcelotConsole.Domain.Services;

public sealed class ConfigurationContributions
{
    public OcelotRateLimitOptions? RateLimitOptions { get; set; }

    public OcelotQoSOptions? QoSOptions { get; set; }

    public OcelotFileCacheOptions? FileCacheOptions { get; set; }

    public OcelotLoadBalancerOptions? LoadBalancerOptions { get; set; }

    public OcelotHttpHandlerOptions? HttpHandlerOptions { get; set; }

    public int? Timeout { get; set; }

    public string? BaseUrl { get; set; }

    public string? RequestIdKey { get; set; }

    public bool HasSettings =>
        RateLimitOptions is not null ||
        QoSOptions is not null ||
        FileCacheOptions is not null ||
        LoadBalancerOptions is not null ||
        HttpHandlerOptions is not null ||
        Timeout is not null ||
        BaseUrl is not null ||
        RequestIdKey is not null;
}
