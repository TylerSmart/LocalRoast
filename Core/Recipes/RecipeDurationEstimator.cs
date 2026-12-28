using System.Text.RegularExpressions;

namespace App.Core.Recipes;

public sealed record RecipeDurationTimerInput(int DurationSeconds, string Label);

public sealed record RecipeDurationStepInput(
    string Instruction,
    IReadOnlyList<RecipeDurationTimerInput>? Timers = null
);

public sealed record RecipeDurationEstimate(
    int? ActiveTimeMinutes,
    int? PassiveTimeMinutes,
    int? TotalTimeMinutes
);

/// <summary>
/// Deterministically estimates active vs. passive cooking times from structured step timers,
/// inline <c>StepTimerToken</c> annotations, and plain-text step instructions without invoking an LLM.
/// </summary>
public static partial class RecipeDurationEstimator
{
    private const int PassiveFallbackThresholdSeconds = 1800; // 30 minutes

    [GeneratedRegex(
        @"\b(?:stir|stirring|whisk|beat|knead|whip|saut[eé]|stir[- ]?fry|toss|sear|brown|fry|grill|broil|toast|blend|mix|massage|fold|constantly|frequently)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 500
    )]
    private static partial Regex ActiveHandsOnVerbRegex();

    [GeneratedRegex(
        @"\b(?:marinat\w*|chill\w*|refrigerat\w*|freez\w*|frozen|soak\w*|brin\w*|ris(?:e|ing)|proof\w*|ferment\w*|rest\w*|cool\w*|steep\w*|infus\w*|thaw\w*|defrost\w*|overnight|slow[- ]?cook\w*|crockpot|set\s+aside|let\s+(?:\w+\s+){0,3}(?:sit|stand|rest|cool|set|chill)|brais\w*|roast\w*|bak(?:e|ing)|simmer\w*|pressure[- ]?cook\w*|smok(?:e|ing)|dehydrat\w*|cur(?:e|ing)|drain\w*)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 500
    )]
    private static partial Regex PassiveWaitVerbRegex();

    public static RecipeDurationEstimate Estimate(
        IReadOnlyList<RecipeDurationStepInput>? steps,
        int ingredientCount,
        int? existingPrepTimeMinutes = null,
        int? existingCookTimeMinutes = null,
        int? existingTotalTimeMinutes = null
    )
    {
        var activeSecs = 0L;
        var passiveSecs = 0L;
        var timerCount = 0;

        if (steps is { Count: > 0 })
        {
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                var stepTimers = CollectStepTimers(step, i + 1);
                foreach (var timer in stepTimers)
                {
                    if (timer.DurationSeconds <= 0)
                    {
                        continue;
                    }

                    timerCount++;
                    if (IsPassiveTimer(timer.Label, step.Instruction, timer.DurationSeconds))
                    {
                        passiveSecs += timer.DurationSeconds;
                    }
                    else
                    {
                        activeSecs += timer.DurationSeconds;
                    }
                }
            }
        }

        if (timerCount > 0)
        {
            var activeTimerMins =
                activeSecs > 0
                    ? Math.Max(1, (int)Math.Round(activeSecs / 60.0, MidpointRounding.AwayFromZero))
                    : 0;
            var passiveTimerMins =
                passiveSecs > 0
                    ? Math.Max(
                        1,
                        (int)Math.Round(passiveSecs / 60.0, MidpointRounding.AwayFromZero)
                    )
                    : 0;

            var prepBaseline =
                existingPrepTimeMinutes
                ?? (
                    ingredientCount > 0
                        ? Math.Clamp((int)Math.Round(ingredientCount * 1.5), 5, 25)
                        : 0
                );

            var active = prepBaseline + activeTimerMins;
            var passive = passiveTimerMins;
            int total;

            if (existingTotalTimeMinutes.HasValue)
            {
                total = Math.Max(0, existingTotalTimeMinutes.Value);
                if (active + passive > total)
                {
                    // When existing total time is smaller than raw summed timers (e.g. parallel prep/cook),
                    // scale passive vs active to fit cleanly within TotalTimeMinutes.
                    if (active > total)
                    {
                        active = total;
                        passive = 0;
                    }
                    else
                    {
                        passive = Math.Max(0, total - active);
                    }
                }
            }
            else
            {
                total = active + passive;
            }

            return new RecipeDurationEstimate(
                ActiveTimeMinutes: active > 0 ? active
                    : existingTotalTimeMinutes.HasValue ? 0
                    : null,
                PassiveTimeMinutes: passive > 0 ? passive : null,
                TotalTimeMinutes: total
            );
        }

        if (existingPrepTimeMinutes.HasValue || existingCookTimeMinutes.HasValue)
        {
            var active = Math.Max(
                0,
                (existingPrepTimeMinutes ?? 0) + (existingCookTimeMinutes ?? 0)
            );
            var total = existingTotalTimeMinutes ?? active;
            if (active > total && existingTotalTimeMinutes.HasValue)
            {
                active = total;
            }

            var passive = total > active ? total - active : (int?)null;
            return new RecipeDurationEstimate(
                ActiveTimeMinutes: active,
                PassiveTimeMinutes: passive,
                TotalTimeMinutes: total
            );
        }

        return new RecipeDurationEstimate(
            ActiveTimeMinutes: null,
            PassiveTimeMinutes: null,
            TotalTimeMinutes: existingTotalTimeMinutes
        );
    }

    private static List<RecipeDurationTimerInput> CollectStepTimers(
        RecipeDurationStepInput step,
        int stepNumber
    )
    {
        var collected = new List<RecipeDurationTimerInput>();

        if (step.Timers is { Count: > 0 })
        {
            foreach (var timer in step.Timers)
            {
                AddDeduplicatedTimer(collected, timer.DurationSeconds, timer.Label);
            }
        }

        if (collected.Count == 0 && !string.IsNullOrWhiteSpace(step.Instruction))
        {
            foreach (
                var token in StepInstructionParser
                    .ExtractTokens(step.Instruction)
                    .OfType<StepTimerToken>()
            )
            {
                if (token.Seconds >= 1)
                {
                    AddDeduplicatedTimer(
                        collected,
                        token.Seconds,
                        !string.IsNullOrWhiteSpace(token.Label)
                            ? token.Label.Trim()
                            : $"Step {stepNumber} timer"
                    );
                }
            }

            if (collected.Count == 0)
            {
                foreach (
                    var plain in RecipeUnitAndSectionHelpers.DetectPlainTextTimers(
                        step.Instruction,
                        stepNumber
                    )
                )
                {
                    AddDeduplicatedTimer(collected, plain.DurationSeconds, plain.Label);
                }
            }
        }

        return collected;
    }

    private static void AddDeduplicatedTimer(
        List<RecipeDurationTimerInput> destination,
        int durationSeconds,
        string? label
    )
    {
        if (durationSeconds <= 0)
        {
            return;
        }

        var cleanLabel = string.IsNullOrWhiteSpace(label) ? "Timer" : label.Trim();
        var isGeneric = IsGenericTimerLabel(cleanLabel);

        for (var i = 0; i < destination.Count; i++)
        {
            var existing = destination[i];
            if (existing.DurationSeconds != durationSeconds)
            {
                continue;
            }

            if (
                string.Equals(existing.Label, cleanLabel, StringComparison.OrdinalIgnoreCase)
                || isGeneric
                || IsGenericTimerLabel(existing.Label)
                || cleanLabel.StartsWith(existing.Label + " ", StringComparison.OrdinalIgnoreCase)
                || existing.Label.StartsWith(cleanLabel + " ", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (IsGenericTimerLabel(existing.Label) && !isGeneric)
                {
                    destination[i] = new RecipeDurationTimerInput(durationSeconds, cleanLabel);
                }
                return;
            }
        }

        destination.Add(new RecipeDurationTimerInput(durationSeconds, cleanLabel));
    }

    private static bool IsGenericTimerLabel(string label) =>
        label.Equals("Timer", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Step ", StringComparison.OrdinalIgnoreCase);

    internal static bool IsPassiveTimer(string? label, string? instruction, int durationSeconds)
    {
        var labelText = label?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(labelText))
        {
            if (ActiveHandsOnVerbRegex().IsMatch(labelText))
            {
                return false;
            }

            if (PassiveWaitVerbRegex().IsMatch(labelText))
            {
                return true;
            }
        }

        var stepText = instruction?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(stepText))
        {
            var hasPassive = PassiveWaitVerbRegex().IsMatch(stepText);
            var hasActive = ActiveHandsOnVerbRegex().IsMatch(stepText);

            if (hasPassive && !hasActive)
            {
                return true;
            }

            if (hasActive && !hasPassive)
            {
                return false;
            }

            // When both appear in one step (e.g. "Sear beef then simmer 2 hours"),
            // longer intervals (>= 15 min) usually correspond to the passive phase.
            if (hasPassive && hasActive)
            {
                return durationSeconds >= 900;
            }
        }

        return durationSeconds >= PassiveFallbackThresholdSeconds;
    }
}
