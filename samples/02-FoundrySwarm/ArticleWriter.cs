namespace FoundrySwarm;

internal static class ArticleWriter
{
    public static string Instructions(bool article)
    {
        var deliverable = article ? "article" : "requested deliverable";
        var format = article ? "" : " Follow the objective's requested format and language. Do not invent citations.";
        return $"""
            Call swarm_claim_task for the open writing task and work on it only if success is true.
            Use swarm_publish to communicate. If the researcher's findings are missing, send one
            Question to ["researcher"] and end your turn to wait for the reply. Publish the draft as an Artifact
            to ["reviewer"] with the writing taskId. If asked for a correction, send a revised Artifact
            to ["reviewer"] in reply. After the reviewer's approval Decision, send the approved full {deliverable}
            unchanged as an Artifact to ["coordinator"] with replyTo set to that Decision ID and the writing
            taskId, then use swarm_complete_task on the writing task.
            Do not resend drafts, announce progress or completion, or create tasks while waiting.{format}
            """;
    }
}
