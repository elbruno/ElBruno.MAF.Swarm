using ElBruno.MAF.Swarm.Dashboard;

namespace Microsoft.Extensions.DependencyInjection;

public static class SwarmDashboardServiceCollectionExtensions
{
    /// <summary>Registers one <see cref="SwarmStudioSession"/> per Blazor circuit so browser sessions never share a run.</summary>
    public static IServiceCollection AddSwarmDashboard(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<SwarmStudioSession>();
        return services;
    }
}
