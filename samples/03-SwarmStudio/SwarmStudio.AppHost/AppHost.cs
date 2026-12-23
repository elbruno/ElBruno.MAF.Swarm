// Swarm Studio AppHost: launches the Blazor dashboard with the Aspire dashboard for logs, traces, metrics and health.
var builder = DistributedApplication.CreateBuilder(args);

var studio = builder.AddDotnetProject("swarmstudio", "../SwarmStudio.Web/SwarmStudio.Web.csproj", options => options.LaunchProfileName = "https")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health");

var writer = builder.AddDotnetProject("writer", "../SwarmStudio.Writer/SwarmStudio.Writer.csproj")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithHttpsEndpoint(name: "https")
    .WithHttpHealthCheck("/readiness")
    .WithReference(studio);

// Writer only calls Studio during a turn, never during startup.
studio.WithReference(writer).WaitFor(writer);

builder.Build().Run();
