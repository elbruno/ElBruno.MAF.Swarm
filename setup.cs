// Configure shared settings and the optional Studio secret: dotnet .\setup.cs
#:package Azure.AI.Projects
#:package Azure.Identity
#:package Microsoft.Extensions.Configuration
#:package Microsoft.Extensions.Configuration.EnvironmentVariables
#:package Microsoft.Extensions.Configuration.Json

using Azure;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.AI.Projects;
using Azure.Identity;

const string SecretsId = "ElBruno.MAF.Swarm-Development";
const string StudioSecretsId = "ElBruno.MAF.Swarm-Studio-AppHost";
const string StudioKey = "Parameters:foundryApiKey";
const string EndpointKey = "Foundry:Endpoint";
const string DeploymentKey = "Foundry:Deployment";
const string SensitiveKey = "Observability:EnableSensitiveData";
const string FileName = "appsettings.Local.json";

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
var path = Path.Combine(root, FileName);
var command = args.Length == 0 ? "configure" : args[0];
if (args.Length > 1 || command is not ("configure" or "--migrate" or "--verify" or "--studio-key" or "--remove-studio-key"))
{
    Console.Error.WriteLine("Usage: dotnet .\\setup.cs [--migrate|--verify|--studio-key|--remove-studio-key]");
    return 1;
}

if (command is "--studio-key" or "--remove-studio-key")
{
    var configured = false;
    var input = command == "--remove-studio-key" ? "REMOVE" : PromptStudioKey(out configured);
    return input is null ? 1 : SaveStudioKey(input, configured, settingsChanged: false);
}

if (!TryReadLocalSettings(path, out var settings, out var readError))
{
    Console.Error.WriteLine(readError);
    return 1;
}

if (command == "--migrate")
{
    return MigrateLegacySettings(path, settings);
}

if (command == "--verify")
{
    return Verify(path);
}

return Configure(path, settings);

static string? PromptStudioKey(out bool configured)
{
    configured = false;
    try
    {
        configured = !string.IsNullOrWhiteSpace(ReadSecrets(StudioSecretsId).GetValueOrDefault(StudioKey));
    }
    catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception or UnauthorizedAccessException or JsonException)
    {
        Console.Error.WriteLine("Could not read the AppHost User Secrets store. No changes were saved.");
        return null;
    }

    Console.WriteLine();
    Console.WriteLine("Optional for Swarm Studio only. Input is hidden.");
    Console.WriteLine($"Foundry API Key: {(configured ? "(configured)" : "(not configured)")}");
    if (configured)
    {
        Console.WriteLine("Enter to keep, type a new key to replace, or type REMOVE to use Azure CLI.");
    }
    Console.Write(configured ? "API Key: " : "API Key [Enter to use Azure CLI]: ");
    var input = ReadHiddenLine()?.Trim();
    if (input is null)
    {
        Console.Error.WriteLine("Setup cancelled. No changes were saved.");
    }
    return input;
}

static int SaveStudioKey(string input, bool configured, bool settingsChanged)
{
    try
    {
        if (input == "REMOVE")
        {
            RunSecrets(null, "remove", StudioKey, "--id", StudioSecretsId);
            configured = false;
            Console.WriteLine("Stored Studio key removed.");
        }
        else if (input.Length > 0)
        {
            // The CLI accepts JSON on stdin. Never put a credential in the process arguments.
            var secret = new JsonObject { [StudioKey] = input };
            RunSecrets(secret.ToJsonString(), "set", "--id", StudioSecretsId);
            configured = true;
            Console.WriteLine("Studio key saved in the AppHost's local User Secrets store.");
        }
    }
    catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
    {
        if (settingsChanged)
        {
            Console.Error.WriteLine("Non-secret settings were saved.");
        }
        Console.Error.WriteLine("Could not update the Studio key. Check dotnet user-secrets and local store permissions.");
        return 1;
    }

    var changed = settingsChanged || input.Length > 0;
    Console.WriteLine(changed ? "Configuration saved." : "Configuration unchanged.");
    var parameter = new ConfigurationBuilder().AddEnvironmentVariables().Build()[StudioKey];
    if (parameter is not null)
    {
        Console.WriteLine("Studio authentication is overridden by the environment (Parameters__foundryApiKey).");
        configured = !string.IsNullOrWhiteSpace(parameter);
    }
    Console.WriteLine($"Swarm Studio Authentication: {(configured ? "API Key" : "AzureCliCredential")}");
    if (!configured)
    {
        Console.WriteLine("Run az login if authentication is required.");
    }
    if (changed)
    {
        Console.WriteLine("Restart Swarm Studio for configuration changes to take effect.");
    }
    Console.WriteLine("No Azure connection or model inference was performed.");
    return 0;
}

static string? ReadHiddenLine()
{
    if (Console.IsInputRedirected)
    {
        return Console.ReadLine();
    }

    var input = new StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key is ConsoleKey.Enter or ConsoleKey.Escape)
        {
            Console.WriteLine();
            return key.Key == ConsoleKey.Enter ? input.ToString() : null;
        }

        if (key.Key == ConsoleKey.Backspace && input.Length > 0)
        {
            input.Length--;
        }
        else if (!char.IsControl(key.KeyChar))
        {
            input.Append(key.KeyChar);
        }
    }
}

static bool TryReadLocalSettings(string path, out JsonObject settings, out string error)
{
    settings = [];
    error = "";
    if (!File.Exists(path))
    {
        return true;
    }

    try
    {
        settings = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
            ?? throw new JsonException("The root JSON value must be an object.");
                if (settings["Foundry"] is not null and not JsonObject ||
                    settings["Observability"] is not null and not JsonObject)
                {
                    throw new JsonException("Configuration sections must be JSON objects.");
                }

                if (settings["Foundry"] is JsonObject foundry &&
                    (foundry["Endpoint"] is not null and not JsonValue ||
                     foundry["Deployment"] is not null and not JsonValue ||
                     foundry["Endpoint"] is JsonValue endpoint && !endpoint.TryGetValue<string>(out _) ||
                     foundry["Deployment"] is JsonValue deployment && !deployment.TryGetValue<string>(out _)))
                {
                    throw new JsonException("Foundry endpoint and deployment settings must be strings.");
                }

                if (settings["Observability"] is JsonObject observability &&
                    observability["EnableSensitiveData"] is JsonValue sensitive &&
                    !bool.TryParse(sensitive.ToString(), out _))
        {
            throw new JsonException("Observability:EnableSensitiveData must be true or false.");
        }

        return true;
    }
    catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
    {
        error = $"Could not read {Path.GetFileName(path)}. Check that the file is readable, valid JSON, and has a JSON object at its root.";
        return false;
    }
}

static Dictionary<string, string> ReadSecrets(string id)
{
    var raw = RunSecrets(null, "list", "--json", "--id", id);
    var start = raw.IndexOf("//BEGIN", StringComparison.Ordinal);
    var end = raw.LastIndexOf("//END", StringComparison.Ordinal);
    if (start < 0 || end < start + "//BEGIN".Length)
    {
        throw new JsonException();
    }

    using var document = JsonDocument.Parse(raw[(start + "//BEGIN".Length)..end]);
    return document.RootElement.EnumerateObject()
        .Where(property => property.Value.ValueKind == JsonValueKind.String)
        .ToDictionary(property => property.Name, property => property.Value.GetString() ?? "", StringComparer.Ordinal);
}

int MigrateLegacySettings(string path, JsonObject settings)
{
    Dictionary<string, string> legacy;
    try
    {
        legacy = ReadSecrets(SecretsId);
    }
    catch (InvalidOperationException)
    {
        Console.Error.WriteLine("Could not read the legacy User Secrets store. No configuration was changed.");
        return 1;
    }
    catch (JsonException)
    {
        Console.Error.WriteLine("The legacy User Secrets data was not valid JSON. No configuration was changed.");
        return 1;
    }

    var changed = false;
    var migrated = new List<string>();
    var ignored = new List<string>();
    foreach (var key in new[] { EndpointKey, DeploymentKey, SensitiveKey })
    {
        if (!legacy.TryGetValue(key, out var value))
        {
            continue;
        }

        if (!IsValidLegacyValue(key, value))
        {
            ignored.Add(key);
            continue;
        }

        if (TryGet(settings, key, out _))
        {
            Console.WriteLine($"[PRESERVED] {key}");
            continue;
        }

        Set(settings, key, value);
        migrated.Add(key);
        changed = true;
    }

    foreach (var key in legacy.Keys.Except([EndpointKey, DeploymentKey, SensitiveKey], StringComparer.Ordinal))
    {
        ignored.Add(key);
    }

    if (changed && !TrySave(path, settings))
    {
        return 1;
    }

    foreach (var key in migrated)
    {
        Console.WriteLine($"[MIGRATED] {key}");
    }

    foreach (var key in ignored.Distinct(StringComparer.Ordinal))
    {
        Console.WriteLine($"[IGNORED] {key}");
    }

    Console.WriteLine(changed ? "Legacy non-secret settings migrated." : "No new recognized settings to migrate.");
    Console.WriteLine("The legacy User Secrets store was not modified.");
    return 0;
}

int Configure(string path, JsonObject settings)
{
    Console.WriteLine("ElBruno.MAF.Swarm local configuration");
    Console.WriteLine($"Configuration file: {path}");
    Console.WriteLine("These application settings are not authentication credentials.");
    Console.WriteLine("The file is local-only and is ignored by Git.");

    var endpoint = Prompt("Foundry Project Endpoint", TryGet(settings, EndpointKey, out var existingEndpoint) ? existingEndpoint : null,
        IsProjectEndpoint, "Use an HTTPS project endpoint ending in /api/projects/<project>.");
    if (endpoint is null)
    {
        return 1;
    }

    var deployment = Prompt("Foundry Model Deployment Name", TryGet(settings, DeploymentKey, out var existingDeployment) ? existingDeployment : null,
        value => !string.IsNullOrWhiteSpace(value), "A deployment name is required.");
    if (deployment is null)
    {
        return 1;
    }

    var keyInput = PromptStudioKey(out var configured);
    if (keyInput is null)
    {
        return 1;
    }

    TryGet(settings, SensitiveKey, out var existingSensitive);
    var sensitiveEnabled = bool.TryParse(existingSensitive, out var currentSensitive) && currentSensitive;
    Console.WriteLine();
    Console.WriteLine("Sensitive telemetry can include prompts, instructions, model responses and tool arguments.");
    Console.WriteLine("It is effective only in Development and is disabled by default.");
    Console.WriteLine($"Current value: {(sensitiveEnabled ? "Enabled" : "Disabled")}");
    bool? choice = null;
    while (choice is null)
    {
        Console.Write("Capture sensitive telemetry? (Y/N, Enter to keep): ");
        var input = Console.ReadLine();
        if (input is null)
        {
            Console.WriteLine();
            Console.WriteLine("Input closed. No changes were saved.");
            return 1;
        }

        choice = input.Trim().ToLowerInvariant() switch
        {
            "" => sensitiveEnabled,
            "y" or "yes" or "true" or "1" => true,
            "n" or "no" or "false" or "0" => false,
            _ => null
        };
        if (choice is null)
        {
            Console.WriteLine("Enter Y or N, or press Enter to keep the current value.");
        }
        else if (input.Trim().Length == 0 && existingSensitive is null && !File.Exists(path))
        {
            choice = false;
        }
    }

    if (!IsProjectEndpoint(endpoint) || string.IsNullOrWhiteSpace(deployment))
    {
        Console.Error.WriteLine("Configuration is invalid. No changes were saved.");
        return 1;
    }

    var changed = !TryGet(settings, EndpointKey, out var savedEndpoint) || savedEndpoint != endpoint ||
        !TryGet(settings, DeploymentKey, out var savedDeployment) || savedDeployment != deployment ||
        !TryGet(settings, SensitiveKey, out var savedSensitive) || !bool.TryParse(savedSensitive, out var savedEnabled) ||
        savedEnabled != choice.Value;
    Set(settings, EndpointKey, endpoint);
    Set(settings, DeploymentKey, deployment);
    Set(settings, SensitiveKey, choice.Value ? "true" : "false");

    if (changed && !TrySave(path, settings))
    {
        return 1;
    }

    return SaveStudioKey(keyInput, configured, changed);
}

static string? Prompt(string label, string? existing, Func<string, bool> isValid, string hint)
{
    Console.WriteLine();
    Console.WriteLine($"{label}: {(string.IsNullOrWhiteSpace(existing) ? "(not configured)" : "(configured)")}");
    while (true)
    {
        Console.Write(string.IsNullOrWhiteSpace(existing) ? "Value: " : "Value [Enter to keep]: ");
        var input = Console.ReadLine();
        if (input is null)
        {
            Console.WriteLine();
            Console.WriteLine("Input closed. No changes were saved.");
            return null;
        }

        input = input.Trim();
        if (input.Length == 0 && !string.IsNullOrWhiteSpace(existing))
        {
            return existing;
        }

        if (input.Length > 0 && isValid(input))
        {
            return input;
        }

        Console.WriteLine(input.Length == 0 ? "A value is required." : hint);
    }
}

int Verify(string path)
{
    var configuration = new ConfigurationBuilder()
        .AddJsonFile(path, optional: true, reloadOnChange: false)
        .AddEnvironmentVariables()
        .Build();
    var endpointText = configuration[EndpointKey]?.Trim();
    var deploymentName = configuration[DeploymentKey]?.Trim();
    var sensitive = configuration[SensitiveKey] ?? "false";
    if (string.IsNullOrWhiteSpace(endpointText) || string.IsNullOrWhiteSpace(deploymentName) ||
        !IsProjectEndpoint(endpointText) || !bool.TryParse(sensitive.Length == 0 ? "false" : sensitive, out _))
    {
        Console.Error.WriteLine("Configuration is missing or invalid. Run dotnet .\\setup.cs to configure it.");
        return 1;
    }

    Console.WriteLine("[PASS] Application configuration is valid.");
    Console.WriteLine("Checking Azure CLI and project metadata only. The optional Studio key is not tested.");
    var credential = new AzureCliCredential();
    try
    {
        _ = credential.GetToken(new TokenRequestContext(["https://ai.azure.com/.default"]));
    }
    catch (Exception error) when (error is CredentialUnavailableException or AuthenticationFailedException)
    {
        Console.Error.WriteLine("[FAIL] Azure CLI is unavailable or has no usable authenticated subscription. Run az login and select an active subscription.");
        return 2;
    }

    Console.WriteLine("[PASS] Azure CLI authentication context is available.");
    try
    {
        var client = new AIProjectClient(new Uri(endpointText), credential);
        var deployments = client.Deployments.GetDeployments();
        var deploymentFound = deployments.Any(item => string.Equals(item.Name, deploymentName, StringComparison.OrdinalIgnoreCase));
        if (!deploymentFound)
        {
            Console.Error.WriteLine("[FAIL] Foundry project metadata was accessible, but the configured deployment was not found.");
            return 3;
        }

        Console.WriteLine("[PASS] Foundry project deployment metadata is accessible.");
        Console.WriteLine("[PASS] Configured deployment exists.");
        Console.WriteLine("[NOT TESTED] Model inference authorization.");
        return 0;
    }
    catch (Exception error) when (error is AuthenticationFailedException or RequestFailedException or HttpRequestException or InvalidOperationException)
    {
        Console.Error.WriteLine($"[FAIL] Foundry project metadata verification failed ({error.GetType().Name}). Check the project endpoint, network access and project RBAC.");
        return 3;
    }
}

bool IsValidLegacyValue(string key, string value) => key switch
{
    EndpointKey => IsProjectEndpoint(value),
    DeploymentKey => !string.IsNullOrWhiteSpace(value),
    SensitiveKey => bool.TryParse(value, out _),
    _ => false
};

static bool IsProjectEndpoint(string value) =>
    Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
    uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is [.., var api, var projects, _] &&
    api.Equals("api", StringComparison.OrdinalIgnoreCase) && projects.Equals("projects", StringComparison.OrdinalIgnoreCase);

static bool TryGet(JsonObject settings, string key, out string value)
{
    var parts = key.Split(':');
    var node = settings[parts[0]]?[parts[1]];
    value = node?.ToString() ?? "";
    return node is not null;
}

static void Set(JsonObject settings, string key, string value)
{
    var parts = key.Split(':');
    var section = settings[parts[0]] as JsonObject;
    if (section is null)
    {
        section = [];
        settings[parts[0]] = section;
    }

    section[parts[1]] = value;
}

static bool TrySave(string path, JsonObject settings)
{
    var temporaryPath = path + ".tmp";
    try
    {
        File.WriteAllText(temporaryPath, settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
        File.Move(temporaryPath, path, overwrite: true);
        return true;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Could not save {Path.GetFileName(path)}. No configuration was changed.");
        if (File.Exists(temporaryPath))
        {
            File.Delete(temporaryPath);
        }

        return false;
    }
}

static string RunSecrets(string? input, params string[] arguments)
{
    var start = new ProcessStartInfo("dotnet")
    {
        RedirectStandardInput = input is not null,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };
    start.ArgumentList.Add("user-secrets");
    foreach (var argument in arguments)
    {
        start.ArgumentList.Add(argument);
    }

    using var process = Process.Start(start) ?? throw new InvalidOperationException();
    var stderr = process.StandardError.ReadToEndAsync();
    if (input is not null)
    {
        process.StandardInput.Write(input);
        process.StandardInput.Close();
    }

    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    _ = stderr.GetAwaiter().GetResult();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException();
}
