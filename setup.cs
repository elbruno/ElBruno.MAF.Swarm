// ElBruno.MAF.Swarm local development configuration.
// Run from anywhere: dotnet run --file .\setup.cs
// Stores values in .NET User Secrets. It never connects to Azure or calls a model.
using System.Diagnostics;
using System.Text.Json;

const string SecretsId = "ElBruno.MAF.Swarm-Development";

// Every local development setting lives here. Add entries when a sample or Aspire app needs a new value.
Setting[] settings =
[
    new("Microsoft Foundry", "Foundry:Endpoint", "Project Endpoint", IsProjectEndpoint,
        "Enter the Foundry project endpoint: https://<resource>.services.ai.azure.com/api/projects/<project>."),
    new("Microsoft Foundry", "Foundry:Deployment", "Deployment Name", value => value.Length > 0,
        "A deployment name is required."),
];

// Projects that read these settings. Each one must declare <UserSecretsId>ElBruno.MAF.Swarm-Development</UserSecretsId>.
string[] projects =
[
    Path.Combine("samples", "02-FoundrySwarm", "FoundrySwarm.csproj"),
    Path.Combine("samples", "03-SwarmStudio", "SwarmStudio.Web", "SwarmStudio.Web.csproj"),
];

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    Console.WriteLine();
    Console.WriteLine("Configuration cancelled. No changes were saved.");
    Environment.Exit(130);
};

Console.WriteLine(new string('=', 50));
Console.WriteLine(" ElBruno.MAF.Swarm");
Console.WriteLine(" Local Development Configuration");
Console.WriteLine(new string('=', 50));

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
foreach (var project in projects)
{
    var path = Path.Combine(root, project);
    if (!File.Exists(path) || !File.ReadAllText(path).Contains($"<UserSecretsId>{SecretsId}</UserSecretsId>"))
    {
        Console.Error.WriteLine($"Warning: {project} does not use UserSecretsId '{SecretsId}'.");
    }
}

Dictionary<string, string> current;
try
{
    var json = RunUserSecrets("list", "--json", "--id", SecretsId);
    var start = json.IndexOf("//BEGIN", StringComparison.Ordinal) + "//BEGIN".Length;
    var end = json.IndexOf("//END", StringComparison.Ordinal);
    using var document = JsonDocument.Parse(json[start..end]);
    current = document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
}
catch (Exception error) when (error is InvalidOperationException or JsonException or ArgumentOutOfRangeException)
{
    Console.Error.WriteLine($"Could not read User Secrets: {error.Message}");
    return 1;
}

var newValues = new Dictionary<string, string>();
string? group = null;
foreach (var setting in settings)
{
    if (setting.Group != group)
    {
        group = setting.Group;
        Console.WriteLine();
        Console.WriteLine(group);
    }

    current.TryGetValue(setting.Key, out var existing);
    Console.WriteLine();
    Console.WriteLine(setting.Label);
    Console.WriteLine(string.IsNullOrEmpty(existing) ? "(not configured)" : "(configured)");

    while (true)
    {
        Console.Write(string.IsNullOrEmpty(existing) ? "New value: " : "New value [Enter to keep]: ");
        var input = Console.ReadLine();
        if (input is null)
        {
            Console.WriteLine();
            Console.WriteLine("Input closed. No changes were saved.");
            return 1;
        }

        input = input.Trim();
        if (input.Length == 0 && !string.IsNullOrEmpty(existing))
        {
            break;
        }

        if (input.Length == 0)
        {
            Console.WriteLine("A value is required.");
        }
        else if (!setting.IsValid(input))
        {
            Console.WriteLine(setting.Hint);
        }
        else
        {
            if (input != existing)
            {
                newValues[setting.Key] = input;
            }

            break;
        }
    }
}

Console.WriteLine();
Console.WriteLine("Updating configuration...");
Console.WriteLine();
try
{
    foreach (var setting in settings)
    {
        if (newValues.TryGetValue(setting.Key, out var value))
        {
            RunUserSecrets("set", setting.Key, value, "--id", SecretsId);
            Console.WriteLine($"[UPDATED] {setting.Key}");
        }
        else
        {
            Console.WriteLine($"[UNCHANGED] {setting.Key}");
        }
    }
}
catch (InvalidOperationException error)
{
    Console.Error.WriteLine($"Could not save User Secrets: {error.Message}");
    return 1;
}

Console.WriteLine();
Console.WriteLine("Configuration completed successfully.");
return 0;

// Matches the FoundrySwarm check: an absolute HTTPS URI ending in /api/projects/<project>.
static bool IsProjectEndpoint(string value) =>
    Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
    uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is [.., var api, var projects, _] &&
    api.Equals("api", StringComparison.OrdinalIgnoreCase) && projects.Equals("projects", StringComparison.OrdinalIgnoreCase);

static string RunUserSecrets(params string[] arguments)
{
    var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
    start.ArgumentList.Add("user-secrets");
    foreach (var argument in arguments)
    {
        start.ArgumentList.Add(argument);
    }

    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start 'dotnet user-secrets'.");
    var drain = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    _ = drain.GetAwaiter().GetResult();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"'dotnet user-secrets {arguments[0]}' exited with code {process.ExitCode}.");
    }

    return output;
}

record Setting(string Group, string Key, string Label, Func<string, bool> IsValid, string Hint);
