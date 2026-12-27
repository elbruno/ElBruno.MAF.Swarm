// HelloSwarm: the smallest real Swarm. A coordinator and two model-backed workers collaborate
// through the shared Blackboard using one Microsoft Foundry deployment.
using Azure.AI.Projects;
using Azure.Identity;
using ElBruno.MAF.Swarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// 1. Read shared local application settings, then apply environment-variable overrides.
IConfiguration settings;
try
{
    settings = new ConfigurationBuilder()
        .AddJsonFile("appsettings.Local.json", optional: true)
        .AddEnvironmentVariables()
        .Build();
}
catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
{
    Console.Error.WriteLine("Could not read appsettings.Local.json. Check that the file is readable and contains valid JSON.");
    return 2;
}

var endpointSetting = settings["Foundry:Endpoint"];
var deployment = settings["Foundry:Deployment"]?.Trim();
if (!IsProjectEndpoint(endpointSetting, out var endpoint) || string.IsNullOrWhiteSpace(deployment))
{
    Console.Error.WriteLine("Microsoft Foundry configuration required or invalid. Run dotnet run --file .\\setup.cs, then az login.");
    return 2;
}

// 2. One IChatClient for the deployment, authenticated with your az login session.
#pragma warning disable AAIP002, OPENAI001
IChatClient model = new AIProjectClient(endpoint, new AzureCliCredential())
    .ProjectOpenAIClient.GetProjectResponsesClient().AsIChatClient(deployment);
#pragma warning restore AAIP002, OPENAI001

// 3. Real Agent Framework agents. The Swarm gives each one the Blackboard tools on every turn.
var swarm = SwarmBuilder.Create()
    .WithCoordinator(new ChatClientAgent(model, name: "coordinator", instructions: """
        Delegate; do not write the answer yourself. Create one task assigned to "researcher" for key facts and one
        task assigned to "writer" for the answer. When both tasks are complete, submit the writer's answer
        verbatim with swarm_finish. Otherwise end your turn and wait.
        """))
    .AddAgent("researcher", new ChatClientAgent(model, name: "researcher", instructions: """
        Use your own knowledge; you cannot browse. Send three short facts as one Finding directly to ["writer"],
        then complete your task.
        """))
    .AddAgent("writer", new ChatClientAgent(model, name: "writer", instructions: """
        Wait for the researcher's Finding. Then write the answer, send it as an Artifact to ["coordinator"],
        and complete your task with the same text.
        """))
    .Build();

// 4. Run one objective and print each Blackboard message as it is published. Ctrl+C cancels.
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, args) => { args.Cancel = true; stop.Cancel(); };
var objective = args.Length > 0 ? string.Join(' ', args)
    : "Explain in under 120 words why .NET developers use IChatClient from Microsoft.Extensions.AI.";

var result = await swarm.RunAsync(objective, evt =>
{
    if (evt is { Kind: SwarmEventKind.MessagePublished, Message: { } message })
    {
        var to = message.Recipients.IsEmpty ? "all" : string.Join(", ", message.Recipients);
        var text = message.Content.ReplaceLineEndings(" ");
        Console.WriteLine($"[{message.Sender} -> {to}] {message.Type}: {(text.Length > 90 ? text[..87] + "..." : text)}");
    }
}, stop.Token);

Console.WriteLine($"{Environment.NewLine}Status: {result.Status}{Environment.NewLine}{result.Output}");
return result.Status == SwarmRunStatus.Completed ? 0 : 1;

static bool IsProjectEndpoint(string? value, out Uri endpoint)
{
    endpoint = null!;
    if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps ||
        parsed.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is not [.., var api, var projects, _] ||
        !api.Equals("api", StringComparison.OrdinalIgnoreCase) || !projects.Equals("projects", StringComparison.OrdinalIgnoreCase))
    {
        return false;
    }

    endpoint = parsed;
    return true;
}
