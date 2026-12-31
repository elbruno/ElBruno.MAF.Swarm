using System.Collections.Immutable;
using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;
using ElBruno.MAF.Swarm.Recording;

namespace SwarmStudio.Web;

public static class HistoricalProjection
{
    public static SwarmDashboardState Create(SwarmRecording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);
        var agents = recording.Agents.Select(agent =>
        {
            var profile = agent.Name switch
            {
                "coordinator" => new SwarmAgentProfile("coordinator", "Coordinator", "Plans and coordinates the work.",
                    SwarmDashboardImages.CoordinatorBee),
                "researcher" => new SwarmAgentProfile("researcher", "Researcher", "Finds relevant information.",
                    SwarmDashboardImages.ResearcherBee),
                "writer" => new SwarmAgentProfile("writer", "Writer", "Drafts and revises.",
                    SwarmDashboardImages.WriterBee),
                "reviewer" => new SwarmAgentProfile("reviewer", "Reviewer", "Reviews and improves the result.",
                    SwarmDashboardImages.ReviewerBee),
                "external-reviewer" => new SwarmAgentProfile("external-reviewer", "External Reviewer",
                    "Reviews external evidence.", SwarmDashboardImages.ReviewerBee),
                _ => new SwarmAgentProfile(agent.Name, agent.Name, agent.Role ?? "Agent")
            };
            var metric = recording.Metrics.PerAgent.FirstOrDefault(item =>
                string.Equals(item.AgentName, agent.Name, StringComparison.OrdinalIgnoreCase));
            SwarmAgentView view = new(profile, agent.FinalState, agent.Turns,
                recording.Messages.Count(message =>
                    string.Equals(message.Sender, agent.Name, StringComparison.OrdinalIgnoreCase)),
                recording.Events.Count(evt =>
                    string.Equals(evt.AgentName, agent.Name, StringComparison.OrdinalIgnoreCase) &&
                    evt.EventKind == nameof(SwarmEventKind.ToolCompleted)),
                agent.Error);
            if (metric is not null)
            {
                view = view with
                {
                    ModelMetrics = new(metric.ModelCalls ?? 0,
                        metric.InputTokenCount,
                        metric.OutputTokenCount,
                        metric.TotalTokenCount,
                        TimeSpan.Zero,
                        metric.InputTokenCount is null &&
                        metric.OutputTokenCount is null &&
                        metric.TotalTokenCount is null &&
                        metric.CachedInputTokenCount is null)
                    {
                        CachedInputTokens = metric.CachedInputTokenCount,
                        CallsKnown = metric.ModelCalls.HasValue,
                        ModelTimeKnown = false,
                        CachedInputIncomplete = metric.InputTokenCount is not null && metric.CachedInputTokenCount is null
                    }
                };
            }
            return view;
        }).ToImmutableArray();

        ImmutableList<SwarmActivitySpan> activity = [];
        foreach (var evt in recording.Events
                     .Where(evt => evt.AgentName is not null)
                     .OrderBy(evt => evt.SequenceNumber)
                     .ThenBy(evt => evt.Timestamp))
        {
            var at = recording.Metadata.StartedAt + evt.RelativeElapsed;
            if (evt.AgentState == SwarmAgentState.Running)
            {
                var open = activity.FindLastIndex(span =>
                    span.End is null &&
                    string.Equals(span.Agent, evt.AgentName, StringComparison.OrdinalIgnoreCase));
                var turn = evt.Turn ?? 0;
                if (open >= 0)
                {
                    if (activity[open].Turn == turn)
                    {
                        continue;
                    }

                    var previousEnd = at >= activity[open].Start ? at : activity[open].Start;
                    activity = activity.SetItem(open, activity[open] with { End = previousEnd });
                }

                activity = activity.Add(new SwarmActivitySpan(evt.AgentName!, turn, at, null));
            }
            else if (evt.AgentState is SwarmAgentState.Waiting or SwarmAgentState.Completed or SwarmAgentState.Failed)
            {
                var index = activity.FindLastIndex(span =>
                    span.End is null &&
                    string.Equals(span.Agent, evt.AgentName, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    var end = at >= activity[index].Start ? at : activity[index].Start;
                    activity = activity.SetItem(index, activity[index] with
                    {
                        End = end
                    });
                }
            }
        }

        if (recording.Metadata.Status is SwarmRunStatus.Completed or
            SwarmRunStatus.Cancelled or
            SwarmRunStatus.Failed or
            SwarmRunStatus.TimedOut)
        {
            var terminal = recording.Metadata.CompletedAt
                ?? recording.Metadata.StartedAt + recording.Metadata.TimelineDuration;
            activity = activity.Select(span =>
            {
                if (span.End is not null)
                {
                    return span;
                }

                var end = terminal >= span.Start ? terminal : span.Start;
                return span with { End = end };
            }).ToImmutableList();
        }

        return new SwarmDashboardState
        {
            Phase = SwarmStudioPhase.Finished,
            RunId = recording.Metadata.RunId,
            StartedAt = recording.Metadata.StartedAt,
            FinishedAt = recording.Metadata.CompletedAt,
            Status = recording.Metadata.Status,
            Output = recording.Mode == SwarmRecordingMode.IncludeContent
                ? recording.FinalOutput
                : null,
            Error = recording.Failure,
            Agents = agents,
            Messages = recording.Mode == SwarmRecordingMode.IncludeContent
                ? recording.Messages.Select(message => new SwarmMessage(
                    message.Id, message.RunId, message.SequenceNumber, message.Timestamp,
                    message.Sender ?? "unknown", message.Recipients, message.Type,
                    message.Content ?? "", message.ReplyTo, message.TaskId)).ToImmutableList()
                : [],
            Tasks = recording.Tasks.Select(task => new SwarmTask(
                task.Id, task.Content ?? "", task.Creator ?? "unknown",
                task.Owner, task.State)).ToImmutableArray(),
            Activity = activity,
            ToolInvocations = recording.Summary.ToolCallCount,
            ModelCalls = recording.Summary.ModelCallCount ?? 0,
            HistoricalModelCalls = recording.Summary.ModelCallCount,
            HistoricalModelMetrics = new SwarmModelMetrics(
                recording.Summary.ModelCallCount ?? 0,
                recording.Metrics.InputTokenCount,
                recording.Metrics.OutputTokenCount,
                recording.Metrics.TotalTokenCount,
                TimeSpan.Zero,
                recording.Metrics.UsageUnknown ||
                    recording.Metrics.InputTokenCount is null ||
                    recording.Metrics.OutputTokenCount is null ||
                    recording.Metrics.TotalTokenCount is null)
            {
                CachedInputTokens = recording.Metrics.CachedInputTokenCount,
                CallsKnown = recording.Summary.ModelCallCount.HasValue,
                ModelTimeKnown = false,
                CachedInputIncomplete = recording.Metrics.InputTokenCount is not null &&
                    recording.Metrics.CachedInputTokenCount is null
            },
            SubmittedObjective = recording.Mode == SwarmRecordingMode.IncludeContent
                ? recording.Objective
                : null
        };
    }
}
