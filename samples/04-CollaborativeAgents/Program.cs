using System.Collections.Concurrent;
using Azure.AI.Projects;
using Azure.Identity;
using CollaborativeAgents;
using ElBruno.MAF.Swarm;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

Console.OutputEncoding = System.Text.Encoding.UTF8;

IConfiguration configuration;
try
{
    configuration = new ConfigurationBuilder()
        .AddUserSecrets<Program>()
        .AddEnvironmentVariables()
        .Build();
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("Could not read development User Secrets. Check the local User Secrets store and environment-variable settings.");
    return 2;
}

var endpointSetting = configuration["Foundry:Endpoint"]?.Trim();
var deployment = configuration["Foundry:Deployment"]?.Trim();
if (string.IsNullOrWhiteSpace(endpointSetting) || string.IsNullOrWhiteSpace(deployment))
{
    var missing = new List<string>();
    if (string.IsNullOrWhiteSpace(endpointSetting))
    {
        missing.Add("Foundry:Endpoint");
    }
    if (string.IsNullOrWhiteSpace(deployment))
    {
        missing.Add("Foundry:Deployment");
    }

    Console.Error.WriteLine($"Missing required settings: {string.Join(", ", missing)}.");
    Console.Error.WriteLine("Configure them from the repository root with: dotnet .\\setup.cs");
    return 2;
}

if (!IsProjectEndpoint(endpointSetting, out var endpoint))
{
    Console.Error.WriteLine("Foundry:Endpoint must be an HTTPS Microsoft Foundry project endpoint.");
    return 2;
}

var modelFailures = new ConcurrentQueue<(string Agent, ModelFailure Failure)>();
var toolFailures = 0;
var model = CreateModel(endpoint, deployment);
var swarm = AgentSwarm.Create(model, (agent, failure) => modelFailures.Enqueue((agent, failure)));

Console.WriteLine("CollaborativeAgents | Microsoft Foundry | AzureCliCredential");
Console.WriteLine("Agents: coordinator, researcher, writer");
Console.WriteLine("Limits: 2 concurrent agents, 12 turns, 3 minutes, 4 tool iterations per model request.");
Console.WriteLine();

using var stop = new CancellationTokenSource();
ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    stop.Cancel();
};
Console.CancelKeyPress += onCancel;

SwarmResult result;
try
{
    result = await swarm.RunAsync(AgentSwarm.Objective, Observe, stop.Token);
}
finally
{
    Console.CancelKeyPress -= onCancel;
}

var completedTasks = result.Tasks.Count(task => task.State == SwarmTaskState.Completed);
Console.WriteLine();
Console.WriteLine($"Swarm status: {result.Status} | Elapsed: {result.Elapsed.TotalSeconds:F2}s");
Console.WriteLine($"Agent turns: {result.Agents.Sum(agent => agent.Turns)} | " +
    $"Messages: {result.Messages.Length} | Tasks: {completedTasks}/{result.Tasks.Length}");
PrintUsage(result.ReportedUsage);

var checks = CheckRun(result);
foreach (var check in checks)
{
    Console.WriteLine($"{(check.Passed ? "PASS" : "FAIL")}: {check.Name}");
}

if (result.Status != SwarmRunStatus.Completed || checks.Any(check => !check.Passed))
{
    ReportFailure(result, modelFailures, toolFailures);
    return result.Status == SwarmRunStatus.Cancelled ? 130 : 1;
}

Console.WriteLine();
Console.WriteLine("Accepted final output");
Console.WriteLine(result.Output);
return 0;

void Observe(SwarmEvent evt)
{
    switch (evt.Kind)
    {
        case SwarmEventKind.SwarmStarted:
            Console.WriteLine("[Swarm] Started");
            break;
        case SwarmEventKind.AgentStateChanged when evt.AgentName is { } agent:
            Console.WriteLine($"[{agent}] {evt.AgentState} (turn {evt.Turn})");
            break;
        case SwarmEventKind.MessagePublished when evt.Message is { } message:
            var recipients = message.Recipients.IsEmpty ? "all" : string.Join(", ", message.Recipients);
            var preview = message.Type is SwarmMessageType.Finding or SwarmMessageType.Artifact
                ? $": {Preview(message.Content, 140)}"
                : "";
            Console.WriteLine($"[{message.Sender}] {message.Type} -> {recipients}{preview}");
            break;
        case SwarmEventKind.TaskCreated when evt.Task is { } task:
            Console.WriteLine($"[Task] Created for {task.Owner ?? "any participant"}");
            break;
        case SwarmEventKind.TaskClaimed when evt.Task is { } task:
            Console.WriteLine($"[Task] Claimed by {task.Owner}");
            break;
        case SwarmEventKind.TaskCompleted when evt.Task is { } task:
            Console.WriteLine($"[Task] Completed by {task.Owner}");
            break;
        case SwarmEventKind.ToolCompleted when evt.AgentName is { } toolAgent:
            var succeeded = evt.ToolSucceeded == true;
            if (!succeeded)
            {
                Interlocked.Increment(ref toolFailures);
            }
            Console.WriteLine($"[{toolAgent}] Tool {evt.ToolName}: {(succeeded ? "succeeded" : "failed")}");
            break;
        case SwarmEventKind.SwarmFinished:
            Console.WriteLine($"[Swarm] Finished: {evt.Status}");
            break;
    }
}

static IChatClient CreateModel(Uri endpoint, string deployment)
{
#pragma warning disable AAIP002, OPENAI001
    return new AIProjectClient(endpoint, new AzureCliCredential())
        .ProjectOpenAIClient.GetProjectResponsesClient().AsIChatClient(deployment);
#pragma warning restore AAIP002, OPENAI001
}

static bool IsProjectEndpoint(string value, out Uri endpoint)
{
    endpoint = null!;
    if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
        parsed.Scheme != Uri.UriSchemeHttps ||
        parsed.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is not [.., var api, var projects, _] ||
        !api.Equals("api", StringComparison.OrdinalIgnoreCase) ||
        !projects.Equals("projects", StringComparison.OrdinalIgnoreCase))
    {
        return false;
    }

    endpoint = parsed;
    return true;
}

static (string Name, bool Passed)[] CheckRun(SwarmResult result)
{
    bool HasOwnedCompletedTask(string owner) => result.Tasks.Any(task =>
        task is { Creator: "coordinator", State: SwarmTaskState.Completed } &&
        string.Equals(task.Owner, owner, StringComparison.OrdinalIgnoreCase));

    var agents = result.Agents.ToDictionary(agent => agent.Name, StringComparer.OrdinalIgnoreCase);
    var finding = result.Messages.FirstOrDefault(message =>
        message is { Sender: "researcher", Type: SwarmMessageType.Finding } &&
        message.Recipients.Any(name => name.Equals("writer", StringComparison.OrdinalIgnoreCase)));
    var artifact = result.Messages.FirstOrDefault(message =>
        message is { Sender: "writer", Type: SwarmMessageType.Artifact } &&
        message.Recipients.Any(name => name.Equals("coordinator", StringComparison.OrdinalIgnoreCase)));
    var coordinatorAccepted = result.Messages.Any(message =>
        message is { Sender: "coordinator", Type: SwarmMessageType.FinalOutput });
    var reusedFinding = finding is not null && artifact is not null && SharesPhrase(finding.Content, artifact.Content);

    return
    [
        ("exactly three agents participated", agents.Count == 3 && agents.Values.All(agent => agent.Turns > 0)),
        ("Coordinator assigned and completed the Researcher task", HasOwnedCompletedTask("researcher")),
        ("Coordinator assigned and completed the Writer task", HasOwnedCompletedTask("writer")),
        ("Researcher sent a Finding to Writer", finding is not null),
        ("Writer used the Finding and sent an Artifact to Coordinator", reusedFinding),
        ("Coordinator accepted nonempty final output", coordinatorAccepted && !string.IsNullOrWhiteSpace(result.Output))
    ];
}

static bool SharesPhrase(string finding, string artifact)
{
    static string[] Words(string value) => System.Text.RegularExpressions.Regex.Matches(value, @"[\p{L}\p{N}]+")
        .Select(match => match.Value)
        .ToArray();

    var findingWords = Words(finding);
    var artifactText = string.Join(' ', Words(artifact));
    for (var index = 0; index + 2 < findingWords.Length; index++)
    {
        var phrase = string.Join(' ', findingWords.Skip(index).Take(3));
        if (artifactText.Contains(phrase, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
    }

    return false;
}

static string Preview(string content, int maximumLength)
{
    var singleLine = string.Join(' ', content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    return singleLine.Length <= maximumLength ? singleLine : $"{singleLine[..(maximumLength - 3)]}...";
}

static void PrintUsage(Microsoft.Extensions.AI.UsageDetails? usage)
{
    static string Value(long? count) => count?.ToString("N0") ?? "not reported";
    if (usage is null ||
        usage.InputTokenCount is null && usage.OutputTokenCount is null && usage.TotalTokenCount is null)
    {
        Console.WriteLine("Provider-reported token usage: not available.");
        return;
    }

    Console.WriteLine($"Provider-reported tokens: input {Value(usage.InputTokenCount)}, " +
        $"output {Value(usage.OutputTokenCount)}, total {Value(usage.TotalTokenCount)}");
}

static void ReportFailure(
    SwarmResult result,
    IEnumerable<(string Agent, ModelFailure Failure)> modelFailures,
    int toolFailures)
{
    var diagnostics = modelFailures.Distinct().ToArray();
    foreach (var (agent, failure) in diagnostics)
    {
        var status = failure.StatusCode is { } code ? $", HTTP {code}" : "";
        Console.Error.WriteLine($"Model {failure.Category} failure for {agent} ({failure.ExceptionType}{status}).");
    }

    if (toolFailures > 0)
    {
        Console.Error.WriteLine($"Tool invocation failures: {toolFailures}.");
    }

    if (result.Status is SwarmRunStatus.Blocked or SwarmRunStatus.TurnLimitReached)
    {
        Console.Error.WriteLine("Coordination or agent instructions did not complete the required tasks and final output.");
    }
    else if (result.Status == SwarmRunStatus.TimedOut)
    {
        Console.Error.WriteLine("The bounded Swarm execution timed out.");
    }
    else if (result.Status == SwarmRunStatus.Failed && diagnostics.Length == 0 && toolFailures == 0)
    {
        var failedAgents = result.Agents.Where(agent => agent.State == SwarmAgentState.Failed)
            .Select(agent => agent.Name);
        Console.Error.WriteLine($"Agent/runtime failure. Failed agents: {string.Join(", ", failedAgents)}.");
    }
    else if (result.Status == SwarmRunStatus.Cancelled)
    {
        Console.Error.WriteLine("The Swarm execution was cancelled.");
    }
}
