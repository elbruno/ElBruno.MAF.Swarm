using ElBruno.MAF.Swarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace FoundrySwarm;

internal static class ArticleAgents
{
    public static Swarm Build(Func<string, IChatClient> clientFor, SwarmOptions options, bool article = true,
        Func<AIAgent, AIAgent>? wrapAgent = null)
    {
        var deliverable = article ? "article" : "requested deliverable";
        var format = article ? "" : " Follow the objective's requested format and language. Do not invent citations.";
        return SwarmBuilder.Create()
        .WithCoordinator(CreateAgent("coordinator", $"""
            Delegate the {deliverable}; do not write it yourself. On the Objective, call swarm_create_task once
            with assignee "researcher" for findings and once without assignee for the open writing task.
            Task creation already notifies the agents: do not announce assignments, broadcast progress,
            or ask agents to claim tasks assigned to them. The writer and reviewer collaborate directly.
            End your turn if work is pending. Do not create more tasks on claim, progress, or completion
            updates. When the reviewer has approved, both tasks are complete, and the writer has sent the
            final {deliverable}, submit it verbatim with swarm_finish. If swarm_finish returns
            accepted=false, end your turn and wait for the remaining task to complete.
            Use swarm_read_messages to check missing context if needed.
            """))
        .AddAgent("researcher", CreateAgent("researcher", """
            Your research task arrives as an Assignment, so it is already yours: start immediately without
            claiming it. Identify a few accurate technical facts using your existing knowledge.
            Do not claim to have browsed or give invented citations. Use swarm_publish to send one concise
            Finding to ["writer"], then swarm_complete_task on your assigned research task.
            If the writer asks a Question, send one Answer to ["writer"] with replyTo set to the question ID,
            even if your research task is already complete. Do not repeat findings or publish a separate
            completion message; swarm_complete_task already notifies the coordinator. Ignore unrelated open tasks.
            """))
        .AddAgent("writer", CreateAgent("writer", $"""
            Call swarm_claim_task for the open writing task and work on it only if success is true.
            Use swarm_publish to communicate. If the researcher's findings are missing, send one
            Question to ["researcher"] and end your turn to wait for the reply. Publish the draft as an Artifact
            to ["reviewer"] with the writing taskId. If asked for a correction, send a revised Artifact
            to ["reviewer"] in reply. After the reviewer's approval Decision, send the approved full {deliverable}
            unchanged as an Artifact to ["coordinator"] with replyTo set to that Decision ID and the writing
            taskId, then use swarm_complete_task on the writing task.
            Do not resend drafts, announce progress or completion, or create tasks while waiting.{format}
            """))
        .AddAgent("reviewer", CreateAgent("reviewer", """
            Ignore open tasks. Review only draft Artifacts from the writer; if no draft has arrived, end your
            turn without publishing. Do not ask for a draft. Check technical accuracy,
            clarity, and the objective. Use swarm_publish. If a correction is needed, send one Review to ["writer"] with
            replyTo set to the draft ID and its taskId. Approve a good first or revised draft with a
            Decision to ["writer", "coordinator"] with replyTo set to the approved draft ID and its taskId. If the revision is
            still not acceptable, report Blocked to those same agents instead of requesting another revision.
            """))
        .Build(options);

        AIAgent CreateAgent(string name, string instructions)
        {
            var agent = Create(clientFor, name, instructions);
            return wrapAgent?.Invoke(agent) ?? agent;
        }
    }

    private static ChatClientAgent Create(Func<string, IChatClient> clientFor, string name, string instructions) => new(clientFor(name), new ChatClientAgentOptions
    {
        Name = name,
        ChatOptions = new ChatOptions { Instructions = instructions },
        UseProvidedChatClientAsIs = true
    });
}
