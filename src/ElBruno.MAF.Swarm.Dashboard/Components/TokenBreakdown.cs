namespace ElBruno.MAF.Swarm.Dashboard.Components;

/// <summary>
/// Derived token values for display. Cached input is part of input, so it is never added to the total.
/// The cached percentage uses token counts, never averaged percentages, and is omitted when the counts do not cover the same calls.
/// </summary>
internal sealed record TokenBreakdown(long? Input, long? CachedInput, long? UncachedInput, long? Output, long? Total,
    double? CachedPercent, bool UsagePartial, bool CachedPartial)
{
    public static TokenBreakdown From(SwarmModelMetrics metrics)
    {
        var input = metrics.InputTokens;
        var cached = metrics.CachedInputTokens;
        var consistent = input is not null && cached is not null && cached <= input;
        return new(input, cached, consistent ? input - cached : null, metrics.OutputTokens, metrics.TotalTokens,
            consistent && !metrics.CachedInputIncomplete && input > 0 ? 100d * cached!.Value / input!.Value : null,
            metrics.UsageIncomplete && (input ?? metrics.OutputTokens ?? metrics.TotalTokens) is not null,
            metrics.CachedInputIncomplete);
    }

    /// <summary>Share of a whole, such as one agent's part of the Swarm's reported total tokens.</summary>
    public static double? Share(long? part, long? whole) => part is { } value && whole is > 0 ? 100d * value / whole.Value : null;

    public static string Percent(double? value) =>
        value is { } percent ? percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%" : "N/A";
}
