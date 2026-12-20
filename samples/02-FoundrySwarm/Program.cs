using System.Diagnostics;
using Azure.AI.Projects;
using Azure.Identity;
using ElBruno.MAF.Swarm;
using FoundrySwarm;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

const string defaultObjective = "Prepare a short technical article for .NET developers explaining how Microsoft.Extensions.AI " +
    "simplifies building AI applications. Include three practical benefits and a concise conclusion.";

IConfiguration configuration;
try
{
    configuration = new ConfigurationBuilder().AddUserSecrets<Program>(optional: true).Build();
}
catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("Could not read FoundrySwarm User Secrets. Check that the sample's local secrets file is readable and valid JSON.");
    return 2;
}

var endpointSetting = configuration["Foundry:Endpoint"]?.Trim();
var deployment = configuration["Foundry:Deployment"]?.Trim();
if (string.IsNullOrWhiteSpace(endpointSetting) || string.IsNullOrWhiteSpace(deployment))
{
    Console.Error.WriteLine("FoundrySwarm requires Foundry:Endpoint and Foundry:Deployment in .NET User Secrets.");
    Console.Error.WriteLine("Configure them from the repository root with: dotnet run --file .\\setup.cs");
    return 2;
}

if (!Uri.TryCreate(endpointSetting, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps ||
    !endpoint.AbsolutePath.Contains("/api/projects/", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Invalid Foundry:Endpoint. Use the Microsoft Foundry project endpoint: https://<resource>.services.ai.azure.com/api/projects/<project>.");
    return 2;
}

var objective = string.Join(' ', args);
if (string.IsNullOrWhiteSpace(objective))
{
    objective = defaultObjective;
}

var options = new SwarmOptions { MaxConcurrency = 2, MaxTurns = 30, Timeout = TimeSpan.FromMinutes(5) };
const int maxToolIterations = 8;
var credential = new AzureCliCredential();
var project = new AIProjectClient(endpoint, credential);
// The project-scoped Responses client accepts a Foundry project endpoint as-is; both APIs are marked experimental.
// AsIChatClient must receive the deployment because the adapter sets the request "model" from its own default.
#pragma warning disable AAIP002, OPENAI001
var model = project.ProjectOpenAIClient.GetProjectResponsesClient().AsIChatClient(deployment);
#pragma warning restore AAIP002, OPENAI001
var measuredModel = new FoundryChatClient(model);
using var client = new FunctionInvokingChatClient(measuredModel) { MaximumIterationsPerRequest = maxToolIterations };
var swarm = ArticleAgents.Build(client, options);

Console.WriteLine($"FoundrySwarm | Deployment: {deployment} | Auth: AzureCliCredential");
Console.WriteLine("Agents: coordinator, researcher, writer, reviewer");
Console.WriteLine($"Limits: {options.MaxConcurrency} concurrent agents, {options.MaxTurns} turns, " +
    $"{options.Timeout.TotalMinutes:g} minutes, {maxToolIterations} tool iterations per turn. Ctrl+C cancels.");
Console.WriteLine();

using var stop = new CancellationTokenSource();
ConsoleCancelEventHandler onCancel = (_, evt) =>
{
    evt.Cancel = true;
    stop.Cancel();
};
Console.CancelKeyPress += onCancel;

var clock = Stopwatch.StartNew();
var toolInvocations = 0;
SwarmResult result;
try
{
    result = await swarm.RunAsync(objective, Observe, stop.Token);
}
finally
{
    Console.CancelKeyPress -= onCancel;
}

var metrics = measuredModel.Snapshot();
Console.WriteLine();
Console.WriteLine($"Swarm status: {result.Status} | Elapsed: {result.Elapsed.TotalSeconds:F2}s");
Console.WriteLine($"Agent turns: {result.Agents.Sum(agent => agent.Turns)} " +
    $"({string.Join(", ", result.Agents.Select(agent => $"{agent.Name}: {agent.Turns}"))})");
Console.WriteLine($"Blackboard messages: {result.Messages.Length} | Tasks created: {result.Tasks.Length} | " +
    $"Tasks completed: {result.Tasks.Count(task => task.State == SwarmTaskState.Completed)}");
Console.WriteLine($"Blackboard tool invocations (reported): {toolInvocations} | Model calls (logical, excluding SDK retries): {metrics.Calls}");
Console.WriteLine($"Reported tokens: input {Count(metrics.Input)}, output {Count(metrics.Output)}, total {Count(metrics.Total)}");

if (result.Status != SwarmRunStatus.Completed)
{
    Console.Error.WriteLine(result.Status switch
    {
        SwarmRunStatus.Cancelled => "FoundrySwarm was cancelled.",
        SwarmRunStatus.TimedOut => "FoundrySwarm reached its execution timeout.",
        SwarmRunStatus.TurnLimitReached => "FoundrySwarm reached its turn limit with work still pending.",
        SwarmRunStatus.Blocked when toolInvocations == 0 => "No Blackboard calls were made. Verify that the deployment supports and uses function calling.",
        SwarmRunStatus.Blocked => "No more agents can make progress. Check the event log for unfinished work or missing review and final output.",
        _ => metrics.Failure ?? "An agent failed. Check the event log, deployment compatibility, and tool-iteration limit."
    });
    return result.Status == SwarmRunStatus.Cancelled ? 130 : 1;
}

if (result.Output is not { } article || article.Trim().Length < 100 ||
    result.Agents.Any(agent => agent.Turns == 0) ||
    !result.Tasks.Any(task => task is { Owner: "researcher", State: SwarmTaskState.Completed }) ||
    !result.Tasks.Any(task => task is { Owner: "writer", State: SwarmTaskState.Completed }) ||
    !result.Messages.Any(message => message is { Sender: "writer", Type: SwarmMessageType.TaskClaimed }) ||
    !result.Messages.Any(message => message is { Sender: "writer", Type: SwarmMessageType.Artifact } && message.Recipients.Contains("coordinator")) ||
    !result.Messages.Any(message => message is { Sender: "reviewer", Type: SwarmMessageType.Decision }))
{
    Console.Error.WriteLine("Sample validation failed: the Swarm completed without enough evidence of a claimed, researched, and reviewed article.");
    return 1;
}

Console.WriteLine();
Console.WriteLine("Final article");
Console.WriteLine(article);
return 0;

void Observe(SwarmEvent evt)
{
    var actor = evt.AgentName ?? "Swarm";
    switch (evt.Kind)
    {
        case SwarmEventKind.SwarmStarted:
            Log(actor, "Started");
            break;
        case SwarmEventKind.AgentStateChanged when evt.AgentState is
            SwarmAgentState.Running or SwarmAgentState.Waiting or SwarmAgentState.Failed or SwarmAgentState.Cancelled:
            Log(actor, $"{evt.AgentState} (turn {evt.Turn})");
            break;
        case SwarmEventKind.MessagePublished when evt.Message is { } message:
            var targets = message.Recipients.IsEmpty ? "all" : string.Join(", ", message.Recipients.Select(name => "@" + name));
            var detail = message.Type switch
            {
                SwarmMessageType.Objective => "Objective received",
                SwarmMessageType.FinalOutput => "Submitted final output",
                _ => $"{message.Type} -> {targets}: {Preview(message.Content)}"
            };
            Log(actor, detail);
            break;
        case SwarmEventKind.ToolCompleted:
            toolInvocations++;
            break;
        case SwarmEventKind.SwarmFinished:
            Log(actor, $"Finished: {evt.Status}");
            break;
    }
}

void Log(string actor, string text) => Console.WriteLine($"[{clock.Elapsed:mm\\:ss\\.fff}] [{actor}] {text}");

static string Count(long? value) => value?.ToString("N0") ?? "N/A";

static string Preview(string content)
{
    var singleLine = string.Join(' ', content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    return singleLine.Length <= 96 ? singleLine : $"{singleLine[..93]}...";
}
