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
var studioProfile = settings["SwarmStudio:Profile"] ?? builder.Configuration["SwarmStudio:Profile"];
if (studioProfile is not null && studioProfile != "ExternalReviewer")
{
    throw new InvalidOperationException("SwarmStudio:Profile must be ExternalReviewer when specified.");
}
// Both configuration providers have read their overrides. Do not let child processes
// inherit AppHost inputs outside the explicit per-resource bindings below.
foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(name =>
    name.StartsWith("Monitor__", StringComparison.OrdinalIgnoreCase) ||
    name.StartsWith("Foundry__", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("SwarmStudio__Profile", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("WorkersHosting", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("WriterHosting", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("WorkerCertificateDirectory", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("WriterCertificateDirectory", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("Parameters__foundryApiKey", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("Parameters__writerCertificatePassword", StringComparison.OrdinalIgnoreCase) ||
    name.Equals("Parameters__workerCertificatePassword", StringComparison.OrdinalIgnoreCase) ||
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
if (studioProfile is not null)
{
    studio.WithEnvironment("SwarmStudio__Profile", studioProfile);
}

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

var allWorkersHosting = builder.Configuration["WorkersHosting"];
var writerHosting = builder.Configuration["WriterHosting"];
if (allWorkersHosting is not null && writerHosting is not null)
{
    throw new InvalidOperationException("WorkersHosting and WriterHosting cannot both be set. Use WorkersHosting for all three workers, or WriterHosting for the legacy Writer-only mode.");
}

if (allWorkersHosting is not null)
{
    switch (allWorkersHosting)
    {
        case "Process":
            AddProcessWorker("researcher");
            AddProcessWorker("writer");
            AddProcessWorker("reviewer");
            break;
        case "Container" when builder.ExecutionContext.IsRunMode:
            var certificateDirectory = builder.Configuration["WorkerCertificateDirectory"];
            if (string.IsNullOrWhiteSpace(certificateDirectory) || !Path.IsPathFullyQualified(certificateDirectory) ||
                !File.Exists(Path.Combine(certificateDirectory, "worker.pfx")) ||
                !File.Exists(Path.Combine(certificateDirectory, "host.pem")) ||
                string.IsNullOrWhiteSpace(builder.Configuration["Parameters:workerCertificatePassword"]))
            {
                throw new InvalidOperationException("Container workers require an absolute WorkerCertificateDirectory with worker.pfx and host.pem, and Parameters:workerCertificatePassword.");
            }

            var certificatePassword = builder.AddParameterFromConfiguration("workerCertificatePassword",
                "Parameters:workerCertificatePassword", secret: true);
            foreach (var name in new[] { "researcher", "writer", "reviewer" })
            {
                AddContainerWorker(name, certificateDirectory, certificatePassword);
            }
            break;
        default:
            throw new InvalidOperationException("WorkersHosting must be Process or Container (local run only).");
    }
}
else
{
    AddProcessWorker("researcher");
    switch (writerHosting ?? "Process")
    {
        case "Process":
            AddProcessWorker("writer");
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
    AddProcessWorker("reviewer");
}
ConfigureInference(studio);

builder.Build().Run();

void AddProcessWorker(string name)
{
    var project = name switch
    {
        "researcher" => "../SwarmStudio.Researcher/SwarmStudio.Researcher.csproj",
        "writer" => "../SwarmStudio.Writer/SwarmStudio.Writer.csproj",
        "reviewer" => "../SwarmStudio.Reviewer/SwarmStudio.Reviewer.csproj",
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };
    ConfigureWorker(builder.AddDotnetProject(name, project).WithHttpsEndpoint(name: "https"));
}

void AddContainerWorker(string name, string certificateDirectory, IResourceBuilder<ParameterResource> certificatePassword)
{
    ConfigureWorker(builder.AddDockerfile(name, "../../..", $"samples/03-SwarmStudio/SwarmStudio.{char.ToUpperInvariant(name[0])}{name[1..]}/Dockerfile")
        .WithHttpsEndpoint(targetPort: 8443, name: "https")
        .WithOtlpExporter()
        .WithEnvironment("ASPNETCORE_URLS", "https://+:8443")
        .WithEnvironment("SwarmStudio__ContainerWorker", "true")
        .WithBindMount(certificateDirectory, "/certs", isReadOnly: true)
        .WithEnvironment("ASPNETCORE_Kestrel__Certificates__Default__Path", "/certs/worker.pfx")
        .WithEnvironment("ASPNETCORE_Kestrel__Certificates__Default__Password", certificatePassword)
        .WithEnvironment("SSL_CERT_DIR", "/certs:/etc/ssl/certs")
        .WithEnvironment("SSL_CERT_FILE", "/certs/host.pem"));
}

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
