namespace SwarmStudio.Web;

internal static class ExternalReviewContext
{
    public const string Profile = "ExternalReviewer";
    public const string Objective = "Review the synthetic ownership claim using the approved external reviewer.";
    public const string TaskContent = "Review the synthetic ownership claim";
    public const string RequestObjective = "Assess whether the synthetic ownership claim meets the checklist.";
    public const string Draft = "Every task in this demonstration has exactly one local owner.";
    public const string Checklist = "The claim must describe local ownership and preserve Coordinator-only final acceptance.";
    public const string PassFinding = "The synthetic claim satisfies the ownership checklist.";
    public const string ReviseFinding = "The synthetic claim needs clarification against the ownership checklist.";

    public static bool IsApprovedResult(string assessment, string finding) =>
        (assessment, finding) is ("pass", PassFinding) or ("revise", ReviseFinding);
}
