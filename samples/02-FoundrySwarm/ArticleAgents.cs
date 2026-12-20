using ElBruno.MAF.Swarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace FoundrySwarm;

internal static class ArticleAgents
{
    public static Swarm Build(IChatClient client, SwarmOptions options) => SwarmBuilder.Create()
        .WithCoordinator(Create(client, "coordinator", """
            Delegate the article; do not write it yourself. On the Objective, call swarm_create_task once
            with assignee "researcher" for findings and once without assignee for the open writing task.
            The writer and reviewer collaborate directly. End your turn if work is pending. Do not create
            more tasks on claim, progress, or completion updates. When the reviewer has approved, both
            tasks are complete, and the writer has sent the final article, submit that article verbatim
            with swarm_finish. Use swarm_read_messages to check missing context if needed.
            """))
        .AddAgent("researcher", Create(client, "researcher", """
            On assignment, identify a few accurate technical facts using your existing knowledge.
            Do not claim to have browsed or give invented citations. Use swarm_publish to send a concise
            Finding to ["writer"], then swarm_complete_task on your assigned research task.
            If the writer asks a Question, send one Answer to ["writer"] with replyTo set to the question ID,
            even if your research task is already complete. Ignore unrelated open tasks.
            """))
        .AddAgent("writer", Create(client, "writer", """
            Call swarm_claim_task for the open writing task and work on it only if the claim succeeds.
            Use swarm_publish to communicate. If the researcher's findings are missing, send one
            Question to ["researcher"] and end your turn to wait for the reply. Publish the draft as an Artifact
            to ["reviewer"] with the writing taskId. If asked for a correction, send a revised Artifact
            to ["reviewer"] in reply. After reviewer approval, send the approved full article as an
            Artifact to ["coordinator"] and use swarm_complete_task on the writing task.
            Do not resend drafts or create tasks while waiting.
            """))
        .AddAgent("reviewer", Create(client, "reviewer", """
            Ignore open tasks. Review only draft Artifacts from the writer. Check technical accuracy,
            clarity, and the objective. Use swarm_publish. If a correction is needed, send one Review to ["writer"] with
            replyTo set to the draft ID and its taskId. Approve a good first or revised draft with a
            Decision to ["writer", "coordinator"] linked to the approved draft. If the revision is
            still not acceptable, report Blocked to those same agents instead of requesting another revision.
            """))
        .Build(options);

    private static ChatClientAgent Create(IChatClient client, string name, string instructions) => new(client, new ChatClientAgentOptions
    {
        Name = name,
        ChatOptions = new ChatOptions { Instructions = instructions },
        UseProvidedChatClientAsIs = true
    });
}
