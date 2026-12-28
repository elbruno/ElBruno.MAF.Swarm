// Swarm Studio AppHost: launches the Blazor dashboard with the Aspire dashboard for logs, traces, metrics and health.
using System.Security.Cryptography;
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
// Both configuration providers have read their overrides. Do not let child processes
// inherit AppHost inputs outside the explicit per-resource bindings below.
foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(name =>
    name.StartsWith("Monitor__", StringComparison.OrdinalIgnoreCase) ||
    name.StartsWith("Foundry__", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("Parameters__foundryApiKey", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("Parameters__monitorToken", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("Parameters__observerPassword", StringComparison.OrdinalIgnoreCase)))
{
    Environment.SetEnvironmentVariable(name, null, EnvironmentVariableTarget.Process);
}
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

if (builder.ExecutionContext.IsRunMode)
{
    var monitor = builder.AddParameter("monitorToken", Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), secret: true);
    var viewer = builder.AddParameterFromConfiguration("observerPassword", "Parameters:observerPassword", secret: true);
    viewer.AsOptional();
    studio.WithEnvironment("Monitor__Application", "studio")
        .WithEnvironment("Monitor__Token", monitor);
    foreach (var key in new[] { "ApprovedObjectiveHash", "ApprovedDeployment" })
    {
        if (builder.Configuration[$"Monitor:{key}"] is { } value)
        {
            studio.WithEnvironment($"Monitor__{key}", value);
        }
    }
    builder.AddDotnetProject("observer", "../SwarmStudio.Observer/SwarmStudio.Observer.csproj")
        .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
        .WithHttpsEndpoint(name: "https")
        .WithHttpHealthCheck("/readiness")
        .WithEnvironment("Monitor__Applications__studio__DisplayName", "Swarm Studio")
        .WithEnvironment("Monitor__Applications__studio__Origin", studio.GetEndpoint("https"))
        .WithEnvironment("Monitor__Applications__studio__Token", monitor)
        .WithEnvironment("Monitor__ViewerPassword", viewer);
}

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
    const string capture = "OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT";
    if (bool.TryParse(builder.Configuration[capture], out var enabled) && !enabled)
    {
        service.WithEnvironment(capture, "false");
    }
    foreach (var key in new[] { "Foundry:Endpoint", "Foundry:Deployment", "Observability:EnableSensitiveData" })
    {
        if (settings[key] is { } value)
        {
            service.WithEnvironment(key.Replace(":", "__", StringComparison.Ordinal), value);
        }
    }
}

builder.Build().Run();
