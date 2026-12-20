using ElBruno.MAF.Swarm;
using HelloSwarm;

// Emit UTF-8 so Unicode text is not degraded when the console uses a legacy code page.
Console.OutputEncoding = System.Text.Encoding.UTF8;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, args) =>
{
    args.Cancel = true;
    stop.Cancel();
};

var chatCalls = 0;
var result = await ArticleSwarm.RunAsync(ShowEvent, stop.Token, () => Interlocked.Increment(ref chatCalls));

Console.WriteLine();
Console.WriteLine("Final output");
Console.WriteLine(result.Output ?? "(none)");
Console.WriteLine();
Console.WriteLine($"Agents: {string.Join(", ", result.Agents.Select(agent => $"{agent.Name} ({agent.Turns} turns)"))}");
Console.WriteLine($"Agent turns: {result.Agents.Sum(agent => agent.Turns)}");
Console.WriteLine($"Chat client calls: {Volatile.Read(ref chatCalls)}");
Console.WriteLine($"Messages exchanged: {result.Messages.Length}");
Console.WriteLine($"Tasks completed: {result.Tasks.Count(task => task.State == SwarmTaskState.Completed)}/{result.Tasks.Length}");
Console.WriteLine($"Elapsed: {result.Elapsed.TotalSeconds:F2}s");
Console.WriteLine($"Status: {result.Status}");
return result.Status == SwarmRunStatus.Completed ? 0 : 1;

static void ShowEvent(SwarmEvent evt)
{
    var actor = evt.AgentName ?? "swarm";
    if (evt is { Kind: SwarmEventKind.MessagePublished, Message: { } message })
    {
        var targets = message.Recipients.IsEmpty ? "all" : string.Join(", ", message.Recipients.Select(name => "@" + name));
        var preview = message.Content.Split('\n')[0].TrimEnd('\r');
        if (preview.Length > 100)
        {
            preview = $"{preview[..97]}...";
        }

        var action = message.Type switch
        {
            SwarmMessageType.Assignment => "Assigned task",
            SwarmMessageType.TaskOpened => "Opened task",
            SwarmMessageType.TaskClaimed => "Claimed task",
            SwarmMessageType.TaskCompleted => "Completed task",
            SwarmMessageType.Artifact when message.ReplyTo is not null => "Revised draft",
            SwarmMessageType.Artifact => "Draft",
            SwarmMessageType.Review => "Requested correction",
            SwarmMessageType.Decision => "Approved",
            SwarmMessageType.FinalOutput => "Submitted final output",
            _ => message.Type.ToString()
        };
        Console.WriteLine($"[{actor}] {action} -> {targets}: {preview}");
    }
    else if (evt is { Kind: SwarmEventKind.AgentStateChanged })
    {
        switch (evt.AgentState)
        {
            case SwarmAgentState.Running:
                Console.WriteLine($"[{actor}] {(evt.Turn == 1 ? "Started" : "Resumed")} (turn {evt.Turn})");
                break;
            case SwarmAgentState.Waiting:
                Console.WriteLine($"[{actor}] Waiting");
                break;
            case SwarmAgentState.Failed:
                Console.WriteLine($"[{actor}] Failed: {evt.Error}");
                break;
        }
    }
    else if (evt is { Kind: SwarmEventKind.SwarmStarted or SwarmEventKind.SwarmFinished })
    {
        Console.WriteLine($"[swarm] {(evt.Status is null ? "Started" : $"Finished: {evt.Status}")}");
    }
}
