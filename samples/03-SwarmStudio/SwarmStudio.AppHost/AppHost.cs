// Swarm Studio AppHost: launches the Blazor dashboard with the Aspire dashboard for logs, traces, metrics and health.
using System.Text.Json;
using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

var localSettings = Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json");
try
{
    builder.Configuration.AddJsonFile(localSettings, optional: true, reloadOnChange: false);
}
catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
{
    throw new InvalidDataException("Could not read the repository-root appsettings.Local.json. Check that it is readable and contains valid JSON.", error);
}
builder.Configuration.AddEnvironmentVariables();
if (builder.Configuration["Observability:EnableSensitiveData"] is { } sensitiveSetting &&
    !bool.TryParse(sensitiveSetting, out _))
{
    Console.Error.WriteLine("Observability:EnableSensitiveData must be true or false. Sensitive telemetry is disabled for this run.");
    builder.Configuration["Observability:EnableSensitiveData"] = "false";
}

var studio = builder.AddDotnetProject("swarmstudio", "../SwarmStudio.Web/SwarmStudio.Web.csproj", options => options.LaunchProfileName = "https")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health");

var writer = builder.AddDotnetProject("writer", "../SwarmStudio.Writer/SwarmStudio.Writer.csproj")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithHttpsEndpoint(name: "https")
    .WithHttpHealthCheck("/readiness")
    .WithReference(studio);

foreach (var key in new[] { "Foundry:Endpoint", "Foundry:Deployment", "Observability:EnableSensitiveData" })
{
    if (builder.Configuration[key] is { } value)
    {
        var environmentKey = key.Replace(":", "__", StringComparison.Ordinal);
        studio.WithEnvironment(environmentKey, value);
        writer.WithEnvironment(environmentKey, value);
    }
}

// Writer only calls Studio during a turn, never during startup.
studio.WithReference(writer).WaitFor(writer);

builder.Build().Run();
