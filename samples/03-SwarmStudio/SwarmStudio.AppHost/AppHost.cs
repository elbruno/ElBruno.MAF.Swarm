// Swarm Studio AppHost: launches the Blazor dashboard with the Aspire dashboard for logs, traces, metrics and health.
using System.Text.Json;
using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

// Do not let the shared settings file supply Aspire secret parameters, or vice versa.
using var settings = new ConfigurationManager();
var localSettings = Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json");
try
{
    settings.AddJsonFile(localSettings, optional: true, reloadOnChange: false);
}
catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
{
    throw new InvalidDataException("Could not read the repository-root appsettings.Local.json. Check that it is readable and contains valid JSON.", error);
}
settings.AddEnvironmentVariables();
if (settings["Observability:EnableSensitiveData"] is { } sensitiveSetting &&
    !bool.TryParse(sensitiveSetting, out _))
{
    Console.Error.WriteLine("Observability:EnableSensitiveData must be true or false. Sensitive telemetry is disabled for this run.");
    settings["Observability:EnableSensitiveData"] = "false";
}

var foundryApiKey = builder.AddParameterFromConfiguration("foundryApiKey", "Parameters:foundryApiKey", secret: true);
if (builder.ExecutionContext.IsRunMode)
{
    foundryApiKey.AsOptional();
}

var studio = builder.AddDotnetProject("swarmstudio", "../SwarmStudio.Web/SwarmStudio.Web.csproj", options => options.LaunchProfileName = "https")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health");

var workers = new[]
{
    builder.AddDotnetProject("researcher", "../SwarmStudio.Researcher/SwarmStudio.Researcher.csproj"),
    builder.AddDotnetProject("writer", "../SwarmStudio.Writer/SwarmStudio.Writer.csproj"),
    builder.AddDotnetProject("reviewer", "../SwarmStudio.Reviewer/SwarmStudio.Reviewer.csproj")
};

foreach (var worker in workers)
{
    worker.WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
        .WithHttpsEndpoint(name: "https")
        .WithHttpHealthCheck("/readiness")
        .WithReference(studio);
    // Only Web waits. Workers call back to the Blackboard during turns, never at startup.
    studio.WithReference(worker).WaitFor(worker);
}

foreach (var service in workers.Prepend(studio))
{
    service.WithEnvironment("Foundry__ApiKey", foundryApiKey);
    foreach (var key in new[] { "Foundry:Endpoint", "Foundry:Deployment", "Observability:EnableSensitiveData" })
    {
        if (settings[key] is { } value)
        {
            service.WithEnvironment(key.Replace(":", "__", StringComparison.Ordinal), value);
        }
    }
}

builder.Build().Run();
