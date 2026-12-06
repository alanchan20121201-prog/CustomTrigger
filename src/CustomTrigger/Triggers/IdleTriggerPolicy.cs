using System.Text.Json.Nodes;
using CustomTrigger.Models;

namespace CustomTrigger.Triggers;

internal static class IdleTriggerPolicy
{
    public const int DefaultStartThresholdMinutes = 10;
    public const int ContinuousThresholdMinutes = 1;

    public static int ThresholdFor(Rule rule, IReadOnlyList<Rule> idleRules)
    {
        if (TryReadThreshold(rule.Trigger.Params, out int explicitThreshold))
        {
            return Math.Clamp(explicitThreshold, 1, 120);
        }

        if (string.Equals(ReadMode(rule), "end", StringComparison.OrdinalIgnoreCase))
        {
            return CanonicalThreshold(idleRules);
        }

        return DefaultStartThresholdMinutes;
    }

    public static int CanonicalThreshold(IReadOnlyList<Rule> idleRules)
    {
        int threshold = int.MaxValue;
        foreach (Rule rule in idleRules)
        {
            if (!string.Equals(ReadMode(rule), "start", StringComparison.OrdinalIgnoreCase) ||
                !TryReadThreshold(rule.Trigger.Params, out int candidate))
            {
                continue;
            }
            threshold = Math.Min(threshold, Math.Clamp(candidate, 1, 120));
        }
        return threshold == int.MaxValue ? ContinuousThresholdMinutes : threshold;
    }

    private static bool TryReadThreshold(JsonObject parameters, out int threshold)
    {
        JsonNode? node = parameters["thresholdMinutes"];
        if (node is null)
        {
            threshold = 0;
            return false;
        }
        try
        {
            threshold = node.GetValue<int>();
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return int.TryParse(node.ToString(), out threshold);
        }
    }

    private static string ReadMode(Rule rule)
    {
        JsonNode? node = rule.Trigger.Params["mode"];
        if (node is null)
        {
            return "";
        }
        try
        {
            return node.GetValue<string>();
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return node.ToString();
        }
    }
}
