// Swarm Studio AppHost: launches the Blazor dashboard with the Aspire dashboard for logs, traces, metrics and health.
var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("swarmstudio", "../SwarmStudio.Web/SwarmStudio.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health");

builder.Build().Run();
