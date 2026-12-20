using ElBruno.MAF.Swarm.Dashboard;
using ElBruno.MAF.Swarm.Dashboard.Components;
using HelloSwarm;

namespace ElBruno.MAF.Swarm.Tests;

public sealed class DashboardTests
{
    private static readonly SwarmAgentProfile[] Profiles =
        [new("coordinator", "Coordinator", "Coordinates"), new("researcher", "Researcher", "Researches")];

    [Fact]
    public async Task DashboardStateMatchesTheRunItWasBuiltFrom()
    {
        var scenario = new SwarmStudioScenario(ArticleSwarm.Objective, Profiles, _ => throw new NotSupportedException());
        var state = SwarmDashboardState.Create(scenario);
        var result = await ArticleSwarm.RunAsync(evt => state = state.Apply(evt), TestContext.Current.CancellationToken);

        Assert.Equal(SwarmStudioPhase.Finished, state.Phase);
        Assert.Equal(result.Status, state.Status);
        Assert.Equal(result.Output, state.Output);
        // Task events also carry their message; the board shows each message once, in runtime order.
        Assert.Equal(result.Messages.Select(message => message.Id), state.Messages.Select(message => message.Id));
        Assert.Equal(result.Tasks.OrderBy(task => task.Id), state.Tasks.OrderBy(task => task.Id));
        Assert.Equal(
            result.Agents.Select(agent => (agent.Name, agent.State, agent.Turns)).OrderBy(agent => agent.Name),
            state.Agents.Select(agent => (agent.Name, agent.State, agent.Turns)).OrderBy(agent => agent.Name));
        // Profiled agents keep their order; agents that only appear in events are added after them.
        Assert.Equal(["coordinator", "researcher"], state.Agents.Take(2).Select(agent => agent.Name));
        Assert.All(state.Activity, span => Assert.NotNull(span.End));
    }

    [Fact]
    public async Task SessionStopsKeepsMessagesAndIgnoresEventsFromEarlierRuns()
    {
        var runs = new List<SwarmRunRequest>();
        var scenario = new SwarmStudioScenario(ArticleSwarm.Objective, Profiles, request =>
        {
            runs.Add(request);
            // Slow enough to stop the first run mid-flight; the second run is instant.
            var delay = runs.Count == 1 ? TimeSpan.FromSeconds(5) : TimeSpan.Zero;
            return ArticleSwarm.RunAsync(request.OnEvent, request.CancellationToken, request.OnModelCall, delay);
        });
        using var session = new SwarmStudioSession();
        session.Use(scenario);

        Assert.True(session.Start());
        Assert.False(session.Start());
        await WaitAsync(session, state => state.Messages.Count > 0);
        session.Stop();
        var stopped = await WaitAsync(session, state => state.Phase == SwarmStudioPhase.Finished);
        Assert.Equal(SwarmRunStatus.Cancelled, stopped.Status);
        Assert.NotEmpty(stopped.Messages);

        session.Reset();
        Assert.Empty(session.State!.Messages);
        Assert.Equal(SwarmStudioPhase.Idle, session.State.Phase);

        Assert.True(session.Start());
        var completed = await WaitAsync(session, state => state.Phase == SwarmStudioPhase.Finished);
        Assert.Equal(SwarmRunStatus.Completed, completed.Status);
        Assert.NotEqual(stopped.RunId, completed.RunId);
        Assert.All(completed.Messages, message => Assert.Equal(completed.RunId, message.RunId));

        // A late callback from the stopped run must not change the current run.
        runs[0].OnEvent(new SwarmEvent(stopped.RunId!.Value, 999, DateTimeOffset.UtcNow, SwarmEventKind.SwarmFinished,
            Status: SwarmRunStatus.Failed));
        runs[0].OnModelCall();
        Assert.Same(completed, session.State);
    }

    [Fact]
    public void MarkdownPreviewTreatsAgentContentAsUntrusted()
    {
        var html = SwarmMarkdown.ToSafeHtml(
            "# Title\n\n<script>alert(1)</script>\n\n[bad](javascript:alert(1)) [tab](java\tscript:x) <javascript:alert(2)> [ok](https://example.com) `code`");

        Assert.Contains("<h1>Title</h1>", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("href=\"https://example.com\"", html);
        Assert.Contains("<code>code</code>", html);
    }

    [Fact]
    public void OnlyLongDocumentLikeMessagesUseCompactPreviews()
    {
        var article = Message(SwarmMessageType.Decision, "# Building AI applications with .NET\n\nFirst.\n\nSecond.");
        var question = Message(SwarmMessageType.Question, "I outlined the article. Which .NET abstractions should I introduce?");
        var shortArtifact = Message(SwarmMessageType.Artifact, "Draft ready.");

        Assert.True(SwarmMarkdown.IsDocument(article));
        Assert.Equal("Building AI applications with .NET", SwarmMarkdown.Title(article.Content));
        Assert.False(SwarmMarkdown.IsDocument(question));
        Assert.False(SwarmMarkdown.IsDocument(shortArtifact));
    }

    private static SwarmMessage Message(SwarmMessageType type, string content) =>
        new(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow, "writer", [], type, content);

    private static async Task<SwarmDashboardState> WaitAsync(SwarmStudioSession session, Func<SwarmDashboardState, bool> condition)
    {
        var reached = new TaskCompletionSource<SwarmDashboardState>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (session.State is { } state && condition(state))
            {
                reached.TrySetResult(state);
            }
        }

        session.Changed += Check;
        try
        {
            Check();
            return await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }
        finally
        {
            session.Changed -= Check;
        }
    }
}
