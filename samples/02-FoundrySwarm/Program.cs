using System.Diagnostics;
using Azure.AI.Projects;
using Azure.Identity;
using ElBruno.MAF.Swarm;
using FoundrySwarm;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

const string defaultObjective = "Prepare a short technical article for .NET developers explaining how Microsoft.Extensions.AI " +
    "simplifies building AI applications. Include three practical benefits and a concise conclusion.";

// Emit UTF-8 so model text (quotes, dashes, non-English letters) is not degraded by a legacy console code page.
Console.OutputEncoding = System.Text.Encoding.UTF8;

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

if (!IsProjectEndpoint(endpointSetting, out var endpoint))
{
    Console.Error.WriteLine("Invalid Foundry:Endpoint. Use the Microsoft Foundry project endpoint: https://<resource>.services.ai.azure.com/api/projects/<project>.");
    return 2;
}

var verbose = args.Contains("--verbose", StringComparer.OrdinalIgnoreCase);
var objective = string.Join(' ', args.Where(arg => !arg.Equals("--verbose", StringComparison.OrdinalIgnoreCase)));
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
using var model = project.ProjectOpenAIClient.GetProjectResponsesClient().AsIChatClient(deployment);
#pragma warning restore AAIP002, OPENAI001
// Each agent shares the model client through its own meter, placed inside its own tool-invocation loop.
var meters = new Dictionary<string, FoundryChatClient>();
var swarm = ArticleAgents.Build(name => new FunctionInvokingChatClient(meters[name] = new FoundryChatClient(model, name, verbose))
{
    MaximumIterationsPerRequest = maxToolIterations
}, options);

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
var toolCalls = new Dictionary<string, int>();
SwarmResult result;
try
{
    result = await swarm.RunAsync(objective, Observe, stop.Token);
}
finally
{
    Console.CancelKeyPress -= onCancel;
}

var usage = result.Agents.ToDictionary(agent => agent.Name, agent => meters[agent.Name].Snapshot());
var toolInvocations = toolCalls.Values.Sum();
long? input = Sum(usage.Values.Select(item => item.Input)), output = Sum(usage.Values.Select(item => item.Output));
long? total = Sum(usage.Values.Select(item => item.Total));
Console.WriteLine();
Console.WriteLine($"Swarm status: {result.Status} | Elapsed: {result.Elapsed.TotalSeconds:F2}s");
Console.WriteLine($"Agent turns: {result.Agents.Sum(agent => agent.Turns)} " +
    $"({string.Join(", ", result.Agents.Select(agent => $"{agent.Name}: {agent.Turns}"))})");
Console.WriteLine($"Blackboard messages: {result.Messages.Length} | Tasks created: {result.Tasks.Length} | " +
    $"Tasks completed: {result.Tasks.Count(task => task.State == SwarmTaskState.Completed)}");
Console.WriteLine($"Blackboard tool invocations (reported): {toolInvocations} | " +
    $"Model calls (logical, excluding SDK retries): {usage.Values.Sum(item => item.Calls)}");
Console.WriteLine($"Reported tokens: input {Count(input)}, output {Count(output)}, total {Count(total)}");

// An agent turn is one Swarm activation; it can make several model calls while the model requests tools.
Console.WriteLine();
Console.WriteLine($"{"Agent",-12}{"Turns",6}{"Calls",7}{"Tools",7}{"Input",10}{"Output",9}{"Total",10}{"Model time",12}");
foreach (var agent in result.Agents)
{
    var item = usage[agent.Name];
    Console.WriteLine($"{agent.Name,-12}{agent.Turns,6}{item.Calls,7}{toolCalls.GetValueOrDefault(agent.Name),7}" +
        $"{Count(item.Input),10}{Count(item.Output),9}{Count(item.Total),10}{item.Duration.TotalSeconds,11:F1}s");
}

if (total is not null && result.ReportedUsage?.TotalTokenCount is { } swarmTotal)
{
    Console.WriteLine(total == swarmTotal
        ? $"Usage check: per-agent total matches the Swarm-reported total ({Count(swarmTotal)})."
        : $"Usage check: per-agent total {Count(total)} differs from the Swarm-reported total {Count(swarmTotal)} " +
            "(failed or cancelled turns do not report usage to the Swarm).");
}

if (result.Status != SwarmRunStatus.Completed)
{
    var failures = result.Agents.Where(agent => agent.State == SwarmAgentState.Failed)
        .Select(agent => $"{agent.Name}: {usage[agent.Name].Failure ?? agent.Error}").ToArray();
    Console.Error.WriteLine(result.Status switch
    {
        SwarmRunStatus.Cancelled => "FoundrySwarm was cancelled.",
        SwarmRunStatus.TimedOut => "FoundrySwarm reached its execution timeout.",
        SwarmRunStatus.TurnLimitReached => "FoundrySwarm reached its turn limit with work still pending.",
        SwarmRunStatus.Blocked when toolInvocations == 0 => "No Blackboard calls were made. Verify that the deployment supports and uses function calling.",
        SwarmRunStatus.Blocked => "No more agents can make progress. Check the event log for unfinished work or missing review and final output.",
        _ when failures.Length > 0 => string.Join(Environment.NewLine, failures),
        _ => "An agent failed. Check the event log, deployment compatibility, and tool-iteration limit."
    });
    return result.Status == SwarmRunStatus.Cancelled ? 130 : 1;
}

// Follow the structured links: draft -> approval Decision (replyTo draft) -> delivery to the coordinator (replyTo approval).
var writing = result.Tasks.FirstOrDefault(task => task is { Owner: "writer", State: SwarmTaskState.Completed });
var approval = writing is null ? null : result.Messages.LastOrDefault(message =>
    message is { Sender: "reviewer", Type: SwarmMessageType.Decision } && message.TaskId == writing.Id &&
    message.Recipients.Contains("coordinator") && result.Messages.Any(draft => draft.Id == message.ReplyTo &&
        draft is { Sender: "writer", Type: SwarmMessageType.Artifact } && draft.TaskId == writing.Id && draft.Recipients.Contains("reviewer")));
var delivery = approval is null ? null : result.Messages.LastOrDefault(message =>
    message is { Sender: "writer", Type: SwarmMessageType.Artifact } && message.ReplyTo == approval.Id &&
    message.TaskId == writing!.Id && message.Recipients.Contains("coordinator"));
(string Name, bool Passed)[] checks =
[
    ("every agent took a turn", result.Agents.All(agent => agent.Turns > 0)),
    ("research task completed", result.Tasks.Any(task => task is { Owner: "researcher", State: SwarmTaskState.Completed })),
    ("writing task claimed and completed", writing is not null &&
        result.Messages.Any(message => message is { Sender: "writer", Type: SwarmMessageType.TaskClaimed } && message.TaskId == writing.Id)),
    ("reviewer approved a writer draft sent to the reviewer", approval is not null),
    ("writer delivered the approved article to the coordinator", delivery is not null),
    ("final output is the delivered article", delivery is not null && result.Output is { } final &&
        Normalize(final) == Normalize(delivery.Content) && final.Trim().Length >= 100)
];
if (checks.Any(check => !check.Passed))
{
    Console.Error.WriteLine("Sample validation failed: " + string.Join("; ", checks.Where(check => !check.Passed).Select(check => check.Name)) + ".");
    return 1;
}

Console.WriteLine();
Console.WriteLine("Final article");
Console.WriteLine(result.Output);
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
        case SwarmEventKind.ToolCompleted when evt.AgentName is { } toolAgent:
            toolCalls[toolAgent] = toolCalls.GetValueOrDefault(toolAgent) + 1;
            break;
        case SwarmEventKind.SwarmFinished:
            Log(actor, $"Finished: {evt.Status}");
            break;
    }
}

void Log(string actor, string text) => Console.WriteLine($"[{clock.Elapsed:mm\\:ss\\.fff}] [{actor}] {text}");

static string Count(long? value) => FoundryChatClient.Count(value);

static long? Sum(IEnumerable<long?> values) => values.Any(value => value.HasValue) ? values.Sum(value => value ?? 0) : null;

static string Normalize(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

// Mirrors setup.cs: an absolute HTTPS URI ending in /api/projects/<project>.
static bool IsProjectEndpoint(string value, out Uri endpoint) =>
    Uri.TryCreate(value, UriKind.Absolute, out endpoint!) && endpoint.Scheme == Uri.UriSchemeHttps &&
    endpoint.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is [.., var api, var projects, _] &&
    api.Equals("api", StringComparison.OrdinalIgnoreCase) && projects.Equals("projects", StringComparison.OrdinalIgnoreCase);

static string Preview(string content)
{
    var singleLine = string.Join(' ', content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    return singleLine.Length <= 96 ? singleLine : $"{singleLine[..93]}...";
}
