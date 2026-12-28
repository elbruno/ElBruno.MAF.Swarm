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
var configuredMonitorToken = builder.Configuration["Parameters:monitorToken"];
// Both configuration providers have read their overrides. Do not let child processes
// inherit AppHost inputs outside the explicit per-resource bindings below.
foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(name =>
    name.StartsWith("Monitor__", StringComparison.OrdinalIgnoreCase) ||
    name.StartsWith("Foundry__", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("Parameters__foundryApiKey", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("Parameters__writerCertificatePassword", StringComparison.OrdinalIgnoreCase) ||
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
    if (configuredMonitorToken is not null &&
        (configuredMonitorToken.Length != 64 || !configuredMonitorToken.All(char.IsAsciiHexDigit) ||
            configuredMonitorToken.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(configuredMonitorToken[0]))))
    {
        throw new InvalidOperationException("Parameters:monitorToken must be a cryptographically generated 64-character hexadecimal token.");
    }

    var monitor = builder.AddParameter("monitorToken",
        configuredMonitorToken ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), secret: true);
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

ConfigureWorker(builder.AddDotnetProject("researcher", "../SwarmStudio.Researcher/SwarmStudio.Researcher.csproj")
    .WithHttpsEndpoint(name: "https"));
switch (builder.Configuration["WriterHosting"] ?? "Process")
{
    case "Process":
        ConfigureWorker(builder.AddDotnetProject("writer", "../SwarmStudio.Writer/SwarmStudio.Writer.csproj")
            .WithHttpsEndpoint(name: "https"));
        break;
    case "Container" when builder.ExecutionContext.IsRunMode:
        var certificateDirectory = builder.Configuration["WriterCertificateDirectory"];
        if (string.IsNullOrWhiteSpace(certificateDirectory) || !Path.IsPathFullyQualified(certificateDirectory) ||
            !File.Exists(Path.Combine(certificateDirectory, "writer.pfx")) ||
            !File.Exists(Path.Combine(certificateDirectory, "host.pem")) ||
            string.IsNullOrWhiteSpace(builder.Configuration["Parameters:writerCertificatePassword"]))
        {
            throw new InvalidOperationException("Container Writer requires an absolute WriterCertificateDirectory with writer.pfx and host.pem, and Parameters:writerCertificatePassword.");
        }

        var certificatePassword = builder.AddParameterFromConfiguration("writerCertificatePassword",
            "Parameters:writerCertificatePassword", secret: true);
        ConfigureWorker(builder.AddDockerfile("writer", "../../..", "samples/03-SwarmStudio/SwarmStudio.Writer/Dockerfile")
            .WithHttpsEndpoint(targetPort: 8443, name: "https")
            .WithOtlpExporter()
            .WithEnvironment("ASPNETCORE_URLS", "https://+:8443")
            .WithEnvironment("SwarmStudio__WriterContainer", "true")
            .WithBindMount(certificateDirectory, "/certs", isReadOnly: true)
            .WithEnvironment("ASPNETCORE_Kestrel__Certificates__Default__Path", "/certs/writer.pfx")
            .WithEnvironment("ASPNETCORE_Kestrel__Certificates__Default__Password", certificatePassword)
            .WithEnvironment("SSL_CERT_DIR", "/certs:/etc/ssl/certs")
            .WithEnvironment("SSL_CERT_FILE", "/certs/host.pem"));
        break;
    default:
        throw new InvalidOperationException("WriterHosting must be Process or Container (local run only).");
}
ConfigureWorker(builder.AddDotnetProject("reviewer", "../SwarmStudio.Reviewer/SwarmStudio.Reviewer.csproj")
    .WithHttpsEndpoint(name: "https"));
ConfigureInference(studio);

builder.Build().Run();

void ConfigureWorker<T>(IResourceBuilder<T> worker)
    where T : class, IResourceWithEndpoints, IResourceWithEnvironment
{
    worker.WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
        .WithHttpHealthCheck("/readiness")
        .WithReference(studio);
    // Only Web waits. Workers call back to the Blackboard during turns, never at startup.
    studio.WithReference(worker.GetEndpoint("https")).WaitFor(worker);
    ConfigureInference(worker);
}

void ConfigureInference<T>(IResourceBuilder<T> service) where T : IResourceWithEnvironment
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
