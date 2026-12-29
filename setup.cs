// Configure console User Secrets and Aspire AppHost parameters: dotnet .\setup.cs
#:package Azure.AI.Projects
#:package Azure.Identity

using Azure;
using Azure.Core;
using Azure.AI.Projects;
using Azure.Identity;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

const string ConsoleSecretsId = "ElBruno.MAF.Swarm.ConsoleSamples";
const string AppHostSecretsId = "ElBruno.MAF.Swarm-Studio-AppHost";
const string LegacySecretsId = "ElBruno.MAF.Swarm-Development";
const string EndpointKey = "Foundry:Endpoint";
const string DeploymentKey = "Foundry:Deployment";
const string AppHostEndpointKey = "Parameters:foundryEndpoint";
const string AppHostDeploymentKey = "Parameters:foundryDeployment";
const string StudioKey = "Parameters:foundryApiKey";
const string SensitiveKey = "Observability:EnableSensitiveData";
const string ProfileKey = "SwarmStudio:Profile";
const string FileName = "appsettings.Local.json";

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
var legacyPath = Path.Combine(root, FileName);
var command = args.Length == 0 ? "configure" : args[0];
if (args.Length > 1 || command is not ("configure" or "--migrate" or "--verify" or "--studio-key" or "--remove-studio-key"))
{
    Console.Error.WriteLine("Usage: dotnet .\\setup.cs [--migrate|--verify|--studio-key|--remove-studio-key]");
    return 1;
}

if (command is "--studio-key" or "--remove-studio-key")
{
    try
    {
        var currentKey = ReadStore(AppHostSecretsId).GetValueOrDefault(StudioKey);
        return ManageStudioKey(command == "--remove-studio-key" ? "REMOVE" : PromptStudioKey(currentKey), currentKey is not null);
    }
    catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception or UnauthorizedAccessException or JsonException)
    {
        Console.Error.WriteLine($"Could not access the AppHost User Secrets store ({error.GetType().Name}). No changes were saved.");
        return 1;
    }
}

try
{
    var consoleSecrets = ReadStore(ConsoleSecretsId);
    var appHostSecrets = ReadStore(AppHostSecretsId);
    if (command == "--verify")
    {
        return Verify(consoleSecrets, appHostSecrets);
    }

    var legacy = ReadLegacySettings(legacyPath);
    var oldSecrets = ReadStore(LegacySecretsId);

    return command == "--migrate"
        ? Migrate(consoleSecrets, appHostSecrets, oldSecrets, legacy)
        : Configure(consoleSecrets, appHostSecrets, oldSecrets, legacy);
}
catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception or UnauthorizedAccessException or JsonException)
{
    Console.Error.WriteLine($"Could not access local configuration ({error.GetType().Name}). No additional settings were saved.");
    return 1;
}

int Configure(
    Dictionary<string, string> consoleSecrets,
    Dictionary<string, string> appHostSecrets,
    Dictionary<string, string> oldSecrets,
    Dictionary<string, string> legacy)
{
    Console.WriteLine("ElBruno.MAF.Swarm local configuration");

    var endpoint = PromptSafeValue(
        "Foundry Project Endpoint",
        [
            ("Console User Secrets", consoleSecrets.GetValueOrDefault(EndpointKey)),
            ("Aspire AppHost parameters", appHostSecrets.GetValueOrDefault(AppHostEndpointKey)),
            ("Legacy JSON", legacy.GetValueOrDefault(EndpointKey)),
            ("Legacy User Secrets", oldSecrets.GetValueOrDefault(EndpointKey))
        ],
        Environment.GetEnvironmentVariable("Foundry__Endpoint"),
        IsProjectEndpoint,
        "Use an HTTPS project endpoint ending in /api/projects/<project>.");
    if (endpoint is null)
    {
        return 1;
    }

    var deployment = PromptSafeValue(
        "Foundry Model Deployment",
        [
            ("Console User Secrets", consoleSecrets.GetValueOrDefault(DeploymentKey)),
            ("Aspire AppHost parameters", appHostSecrets.GetValueOrDefault(AppHostDeploymentKey)),
            ("Legacy JSON", legacy.GetValueOrDefault(DeploymentKey)),
            ("Legacy User Secrets", oldSecrets.GetValueOrDefault(DeploymentKey))
        ],
        Environment.GetEnvironmentVariable("Foundry__Deployment"),
        value => !string.IsNullOrWhiteSpace(value),
        "A deployment name is required.");
    if (deployment is null)
    {
        return 1;
    }

    var currentKey = appHostSecrets.GetValueOrDefault(StudioKey);
    var apiKey = PromptStudioKey(currentKey);
    if (apiKey is null)
    {
        Console.WriteLine("Setup cancelled. No changes were saved.");
        return 1;
    }

    var sensitiveSetting = appHostSecrets.GetValueOrDefault(SensitiveKey) ??
        legacy.GetValueOrDefault(SensitiveKey) ??
        oldSecrets.GetValueOrDefault(SensitiveKey);
    var effectiveSensitive = Environment.GetEnvironmentVariable("Observability__EnableSensitiveData");
    if (effectiveSensitive is not null)
    {
        Console.WriteLine("Sensitive telemetry has an environment override; Enter keeps the stored preference.");
    }

    var sensitiveEnabled = bool.TryParse(sensitiveSetting, out var savedSensitive) && savedSensitive;
    Console.WriteLine();
    Console.WriteLine("Sensitive telemetry");
    Console.WriteLine($"Current: {(sensitiveEnabled ? "Enabled" : "Disabled")}");
    bool? choice = null;
    while (choice is null)
    {
        Console.Write("New value [Y/N, Enter to keep]: ");
        var input = Console.ReadLine();
        if (input is null)
        {
            Console.WriteLine("Setup cancelled. No changes were saved.");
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
    }

    var sensitiveValue = choice.Value ? "true" : "false";
    var consoleChanged = consoleSecrets.GetValueOrDefault(EndpointKey) != endpoint ||
        consoleSecrets.GetValueOrDefault(DeploymentKey) != deployment;
    var appHostChanged = appHostSecrets.GetValueOrDefault(AppHostEndpointKey) != endpoint ||
        appHostSecrets.GetValueOrDefault(AppHostDeploymentKey) != deployment ||
        appHostSecrets.GetValueOrDefault(SensitiveKey) != sensitiveValue;

    consoleSecrets[EndpointKey] = endpoint;
    consoleSecrets[DeploymentKey] = deployment;
    appHostSecrets[AppHostEndpointKey] = endpoint;
    appHostSecrets[AppHostDeploymentKey] = deployment;
    appHostSecrets[SensitiveKey] = sensitiveValue;

    if (consoleChanged)
    {
        WriteStore(ConsoleSecretsId, consoleSecrets);
        VerifyWrite(ConsoleSecretsId, EndpointKey, endpoint);
        VerifyWrite(ConsoleSecretsId, DeploymentKey, deployment);
    }
    if (appHostChanged)
    {
        WriteStore(AppHostSecretsId, appHostSecrets);
        VerifyWrite(AppHostSecretsId, AppHostEndpointKey, endpoint);
        VerifyWrite(AppHostSecretsId, AppHostDeploymentKey, deployment);
        VerifyWrite(AppHostSecretsId, SensitiveKey, sensitiveValue);
    }

    var keyResult = ManageStudioKey(apiKey, currentKey is not null, settingsChanged: consoleChanged || appHostChanged);
    if (keyResult != 0)
    {
        return keyResult;
    }

    appHostSecrets = ReadStore(AppHostSecretsId);
    Console.WriteLine($"Console User Secrets: {Configured(consoleSecrets.GetValueOrDefault(EndpointKey), consoleSecrets.GetValueOrDefault(DeploymentKey))}");
    Console.WriteLine($"Aspire AppHost parameters: {Configured(appHostSecrets.GetValueOrDefault(AppHostEndpointKey), appHostSecrets.GetValueOrDefault(AppHostDeploymentKey))}");
    Console.WriteLine($"Aspire API key: {(string.IsNullOrWhiteSpace(appHostSecrets.GetValueOrDefault(StudioKey)) ? "Not configured (hidden)" : "Configured (hidden)")}");
    Console.WriteLine($"Sensitive telemetry: {(choice.Value ? "Enabled" : "Disabled")}");
    return 0;
}

int Migrate(
    Dictionary<string, string> consoleSecrets,
    Dictionary<string, string> appHostSecrets,
    Dictionary<string, string> oldSecrets,
    Dictionary<string, string> legacy)
{
    var conflicts = new List<string>();
    var changedConsole = false;
    var changedAppHost = false;
    foreach (var (canonical, appHostKey) in new[] { (EndpointKey, AppHostEndpointKey), (DeploymentKey, AppHostDeploymentKey) })
    {
        var consoleValue = consoleSecrets.GetValueOrDefault(canonical);
        var appHostValue = appHostSecrets.GetValueOrDefault(appHostKey);
        var sourceValues = new[]
        {
            (Name: "legacy JSON", Value: legacy.GetValueOrDefault(canonical)),
            (Name: "legacy User Secrets", Value: oldSecrets.GetValueOrDefault(canonical))
        }.Where(item => !string.IsNullOrWhiteSpace(item.Value)).ToArray();
        var existingValues = new[] { consoleValue, appHostValue }.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal).ToArray();
        var allValues = existingValues.Concat(sourceValues.Select(item => item.Value!)).Distinct(StringComparer.Ordinal).ToArray();
        if (allValues.Length > 1)
        {
            var sourceNames = new List<string>();
            if (!string.IsNullOrWhiteSpace(consoleValue))
            {
                sourceNames.Add("Console User Secrets");
            }
            if (!string.IsNullOrWhiteSpace(appHostValue))
            {
                sourceNames.Add("Aspire AppHost parameters");
            }
            sourceNames.AddRange(sourceValues.Select(item => item.Name));
            conflicts.Add($"{canonical}: conflicting values in {string.Join(", ", sourceNames)}.");
            continue;
        }

        var chosen = existingValues.FirstOrDefault() ?? sourceValues.FirstOrDefault().Value;
        if (chosen is null)
        {
            continue;
        }

        if (canonical == EndpointKey ? !IsProjectEndpoint(chosen) : string.IsNullOrWhiteSpace(chosen))
        {
            Console.WriteLine($"[IGNORED] {canonical}");
            continue;
        }

        if (consoleValue is null)
        {
            consoleSecrets[canonical] = chosen;
            changedConsole = true;
            Console.WriteLine($"[MIGRATED] Console User Secrets: {canonical}");
        }
        if (appHostValue is null)
        {
            appHostSecrets[appHostKey] = chosen;
            changedAppHost = true;
            Console.WriteLine($"[MIGRATED] Aspire AppHost parameter: {appHostKey}");
        }
        else
        {
            Console.WriteLine($"[PRESERVED] Aspire AppHost parameter: {appHostKey}");
        }
    }

    foreach (var key in new[] { SensitiveKey, ProfileKey })
    {
        var existing = appHostSecrets.GetValueOrDefault(key);
        var sources = new[] { legacy.GetValueOrDefault(key), oldSecrets.GetValueOrDefault(key) }
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal).ToArray();
        if (existing is not null && sources.Any(value => value != existing))
        {
            var sourceNames = new List<string> { "Aspire AppHost parameters" };
            if (!string.IsNullOrWhiteSpace(legacy.GetValueOrDefault(key)))
            {
                sourceNames.Add("legacy JSON");
            }
            if (!string.IsNullOrWhiteSpace(oldSecrets.GetValueOrDefault(key)))
            {
                sourceNames.Add("legacy User Secrets");
            }
            conflicts.Add($"{key}: conflicting values in {string.Join(", ", sourceNames)}.");
            continue;
        }

        if (existing is null && sources.Length == 1 &&
            (key != SensitiveKey || bool.TryParse(sources[0], out _)) &&
            (key != ProfileKey || sources[0] == "ExternalReviewer"))
        {
            appHostSecrets[key] = sources[0]!;
            changedAppHost = true;
            Console.WriteLine($"[MIGRATED] Aspire AppHost setting: {key}");
        }
    }

    if (conflicts.Count > 0)
    {
        foreach (var conflict in conflicts)
        {
            Console.WriteLine($"[CONFLICT] {conflict}");
        }
        Console.Error.WriteLine("No configuration was changed. Run dotnet .\\setup.cs to choose the values to keep.");
        return 1;
    }

    if (changedConsole)
    {
        WriteStore(ConsoleSecretsId, consoleSecrets);
        foreach (var key in new[] { EndpointKey, DeploymentKey })
        {
            if (consoleSecrets.TryGetValue(key, out var value))
            {
                VerifyWrite(ConsoleSecretsId, key, value);
            }
        }
    }
    if (changedAppHost)
    {
        WriteStore(AppHostSecretsId, appHostSecrets);
        foreach (var key in new[] { AppHostEndpointKey, AppHostDeploymentKey, SensitiveKey, ProfileKey })
        {
            if (appHostSecrets.TryGetValue(key, out var value))
            {
                VerifyWrite(AppHostSecretsId, key, value);
            }
        }
    }

    Console.WriteLine(changedConsole || changedAppHost
        ? "Legacy settings migrated to standard User Secrets and Aspire parameters."
        : "No new recognized settings to migrate.");
    Console.WriteLine("The legacy JSON file and legacy User Secrets store were not modified.");
    return 0;
}

int Verify(Dictionary<string, string> consoleSecrets, Dictionary<string, string> appHostSecrets)
{
    var consoleEndpoint = Environment.GetEnvironmentVariable("Foundry__Endpoint") ?? consoleSecrets.GetValueOrDefault(EndpointKey);
    var consoleDeployment = Environment.GetEnvironmentVariable("Foundry__Deployment") ?? consoleSecrets.GetValueOrDefault(DeploymentKey);
    var appHostEndpoint = Environment.GetEnvironmentVariable("Parameters__foundryEndpoint") ?? appHostSecrets.GetValueOrDefault(AppHostEndpointKey);
    var appHostDeployment = Environment.GetEnvironmentVariable("Parameters__foundryDeployment") ?? appHostSecrets.GetValueOrDefault(AppHostDeploymentKey);
    if (!IsProjectEndpoint(consoleEndpoint) || string.IsNullOrWhiteSpace(consoleDeployment) ||
        !IsProjectEndpoint(appHostEndpoint) || string.IsNullOrWhiteSpace(appHostDeployment))
    {
        Console.Error.WriteLine("Console User Secrets or Aspire AppHost parameters are missing or invalid. Run dotnet .\\setup.cs.");
        return 1;
    }

    Console.WriteLine("[PASS] Console User Secrets configuration is valid.");
    Console.WriteLine("[PASS] Aspire AppHost parameter configuration is valid.");
    Console.WriteLine("[PASS] Environment variables override their corresponding stores.");
    Console.WriteLine("Checking Azure CLI and project metadata only. Model inference and the optional Studio API key are not tested.");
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
        var client = new AIProjectClient(new Uri(consoleEndpoint!), credential);
        var deployments = client.Deployments.GetDeployments();
        var deploymentFound = deployments.Any(item => string.Equals(item.Name, consoleDeployment, StringComparison.OrdinalIgnoreCase));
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

string? PromptSafeValue(
    string label,
    (string Source, string? Value)[] values,
    string? environmentOverride,
    Func<string, bool> isValid,
    string hint)
{
    var stored = values.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Value)).Value;
    Console.WriteLine();
    Console.WriteLine(label);
    Console.WriteLine($"Current: {(string.IsNullOrWhiteSpace(stored) ? "Not configured" : "Configured")}");
    foreach (var (source, _) in values.Where(item => !string.IsNullOrWhiteSpace(item.Value)))
    {
        Console.WriteLine($"{source}: Configured");
    }
    if (environmentOverride is not null)
    {
        Console.WriteLine("Environment override is set (not written to User Secrets).");
    }

    while (true)
    {
        Console.Write("New value [Enter to keep]: ");
        var input = Console.ReadLine();
        if (input is null)
        {
            Console.WriteLine("Setup cancelled. No changes were saved.");
            return null;
        }

        input = input.Trim();
        if (input.Length == 0 && !string.IsNullOrWhiteSpace(stored) && isValid(stored))
        {
            return stored;
        }
        if (input.Length > 0 && isValid(input))
        {
            return input;
        }
        Console.WriteLine(input.Length == 0 ? "A value is required." : hint);
    }
}

string? PromptStudioKey(string? current)
{
    Console.WriteLine();
    Console.WriteLine("Foundry API Key");
    Console.WriteLine($"Current: {(string.IsNullOrWhiteSpace(current) ? "Not configured" : "Configured (hidden)")}");
    Console.WriteLine("Enter to keep, type a new key, or REMOVE:");
    Console.Write("API Key: ");
    var input = ReadHiddenLine()?.Trim();
    if (input is null)
    {
        Console.WriteLine();
        Console.WriteLine("Setup cancelled. No changes were saved.");
    }
    return input;
}

int ManageStudioKey(string? input, bool configured, bool settingsChanged = false)
{
    if (input is null)
    {
        Console.Error.WriteLine("Setup cancelled. No changes were saved.");
        return 1;
    }

    var store = ReadStore(AppHostSecretsId);
    if (input == "REMOVE")
    {
        if (store.Remove(StudioKey))
        {
            _ = RunSecrets(null, "remove", StudioKey, "--id", AppHostSecretsId);
            VerifyRemoved(AppHostSecretsId, StudioKey);
        }
        configured = false;
        Console.WriteLine("Stored Studio key removed.");
    }
    else if (input.Length > 0)
    {
        store[StudioKey] = input;
        WriteStore(AppHostSecretsId, store);
        VerifyWrite(AppHostSecretsId, StudioKey, input);
        configured = true;
        Console.WriteLine("Studio key saved in the AppHost's local User Secrets store.");
    }
    else
    {
        configured = !string.IsNullOrWhiteSpace(store.GetValueOrDefault(StudioKey));
    }

    var environmentKey = Environment.GetEnvironmentVariable("Parameters__foundryApiKey");
    if (environmentKey is not null)
    {
        Console.WriteLine("Studio API key is overridden by the environment (Parameters__foundryApiKey).");
        configured = !string.IsNullOrWhiteSpace(environmentKey);
    }

    var changed = settingsChanged || input.Length > 0;
    Console.WriteLine(changed ? "Configuration saved and verified." : "Configuration unchanged.");
    Console.WriteLine($"Studio authentication: {(configured ? "API Key" : "Azure CLI")}");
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

static Dictionary<string, string> ReadLegacySettings(string path)
{
    var settings = new Dictionary<string, string>(StringComparer.Ordinal);
    if (!File.Exists(path))
    {
        return settings;
    }

    using var document = JsonDocument.Parse(File.ReadAllText(path));
    if (document.RootElement.ValueKind != JsonValueKind.Object)
    {
        throw new JsonException("Legacy settings root must be a JSON object.");
    }

    foreach (var (section, key) in new[] { ("Foundry", "Endpoint"), ("Foundry", "Deployment"), ("Observability", "EnableSensitiveData"), ("SwarmStudio", "Profile") })
    {
        if (document.RootElement.TryGetProperty(section, out var sectionValue) &&
            sectionValue.ValueKind == JsonValueKind.Object &&
            sectionValue.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String)
        {
            settings[$"{section}:{key}"] = value.GetString() ?? "";
        }
        else if (document.RootElement.TryGetProperty(section, out sectionValue) &&
            sectionValue.ValueKind == JsonValueKind.Object &&
            sectionValue.TryGetProperty(key, out value) &&
            value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            settings[$"{section}:{key}"] = value.GetBoolean() ? "true" : "false";
        }
    }

    return settings;
}

static Dictionary<string, string> ReadStore(string id)
{
    var raw = RunSecrets(null, "list", "--json", "--id", id);
    var start = raw.IndexOf("//BEGIN", StringComparison.Ordinal);
    var end = raw.LastIndexOf("//END", StringComparison.Ordinal);
    if (start < 0 || end < start + "//BEGIN".Length)
    {
        throw new JsonException("User Secrets output was not valid JSON.");
    }

    using var document = JsonDocument.Parse(raw[(start + "//BEGIN".Length)..end]);
    return document.RootElement.EnumerateObject()
        .Where(property => property.Value.ValueKind == JsonValueKind.String)
        .ToDictionary(property => property.Name, property => property.Value.GetString() ?? "", StringComparer.Ordinal);
}

static void WriteStore(string id, Dictionary<string, string> values)
{
    var json = new JsonObject();
    foreach (var (key, value) in values)
    {
        json[key] = value;
    }

    _ = RunSecrets(json.ToJsonString(), "set", "--id", id);
}

static void VerifyWrite(string id, string key, string expected)
{
    if (!ReadStore(id).TryGetValue(key, out var actual) || actual != expected)
    {
        throw new IOException($"Could not verify User Secrets setting {key} in store {id}.");
    }
}

static void VerifyRemoved(string id, string key)
{
    if (ReadStore(id).ContainsKey(key))
    {
        throw new IOException($"Could not verify removal of User Secrets setting {key}.");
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

static bool IsProjectEndpoint(string? value) =>
    Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
    uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is [.., var api, var projects, _] &&
    api.Equals("api", StringComparison.OrdinalIgnoreCase) && projects.Equals("projects", StringComparison.OrdinalIgnoreCase);

static string Configured(string? endpoint, string? deployment) =>
    IsProjectEndpoint(endpoint) && !string.IsNullOrWhiteSpace(deployment) ? "Configured" : "Not configured";
