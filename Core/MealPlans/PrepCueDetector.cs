using System.Text.RegularExpressions;

namespace App.Core.MealPlans;

public static partial class PrepCueDetector
{
    private const int FourHoursSeconds = 4 * 3600;
    private const int MaxCueLength = 80;

    [GeneratedRegex(@"\|\|\{.*?\}\|\|", RegexOptions.Singleline)]
    private static partial Regex InlineTokenRegex();

    [GeneratedRegex(
        @"\b(?<verb>marinat\w*|brin\w*|soak\w*|thaw\w*|defrost\w*|chill\w*|refrigerat\w*|ris(?:e|ing)|proof\w*|ferment\w*|cur(?:e|ing)|steep\w*|infus\w*|freez\w*|rest\w*)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex PrepVerbRegex();

    [GeneratedRegex(
        @"\b(?:overnight|the\s+night\s+before|(?:a|\d+)\s+days?\s+(?:ahead|before|in\s+advance))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex OvernightOrDayAheadRegex();

    [GeneratedRegex(
        @"(?<min>\d+(?:\.\d+)?)\s*(?:[-–to]+\s*\d+(?:\.\d+)?)?\s*(?:hr|hrs|hour|hours)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex LongHourDurationRegex();

    [GeneratedRegex(
        @"\b(?:bak(?:e|ing)|roast\w*|simmer\w*|brais\w*|slow[- ]?cook\w*|crockpot)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex PassiveCookOnlyVerbRegex();

    public static IReadOnlyList<string> DetectPrepCues(
        string recipeTitle,
        IEnumerable<string> stepInstructions,
        IEnumerable<(int DurationSeconds, string? Label)> stepTimers,
        IEnumerable<string>? ingredientNotes = null
    )
    {
        var cues = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCue(string cue)
        {
            var trimmed = cue.Trim();
            if (trimmed.Length == 0)
            {
                return;
            }
            if (trimmed.Length > MaxCueLength)
            {
                trimmed = trimmed[..(MaxCueLength - 1)].TrimEnd() + "…";
            }
            if (seen.Add(trimmed))
            {
                cues.Add(trimmed);
            }
        }

        var stepList = (stepInstructions ?? []).ToList();
        foreach (var rawStep in stepList)
        {
            if (cues.Count >= 2 || string.IsNullOrWhiteSpace(rawStep))
            {
                continue;
            }

            var plain = InlineTokenRegex().Replace(rawStep, " ");
            var clauses = plain.Split(
                ['.', '!', '?', ';', '\n'],
                StringSplitOptions.RemoveEmptyEntries
            );
            foreach (var clauseRaw in clauses)
            {
                if (cues.Count >= 2)
                {
                    break;
                }

                var clause = clauseRaw.Trim();
                if (clause.Length == 0)
                {
                    continue;
                }

                var verbMatch = PrepVerbRegex().Match(clause);
                var hasOvernight = OvernightOrDayAheadRegex().IsMatch(clause);
                var hourMatch = FindFourPlusHourMatch(clause);

                if (hasOvernight)
                {
                    if (verbMatch.Success)
                    {
                        var label = CapitalizeFirst(verbMatch.Groups["verb"].Value);
                        AddCue($"{label} overnight / ahead");
                    }
                    else
                    {
                        AddCue("Advance prep needed the night before");
                    }
                    continue;
                }

                if (hourMatch.HasValue && verbMatch.Success)
                {
                    if (
                        PassiveCookOnlyVerbRegex().IsMatch(clause)
                        && verbMatch.Index > clause.Length / 2
                    )
                    {
                        // Avoid flagging pure long slow-roasts unless a clear advance prep verb leads
                        if (!IsDefinitelyPrepVerb(verbMatch.Groups["verb"].Value))
                        {
                            continue;
                        }
                    }

                    var label = CapitalizeFirst(verbMatch.Groups["verb"].Value);
                    var hrs =
                        hourMatch.Value % 1m == 0m
                            ? ((int)hourMatch.Value).ToString()
                            : hourMatch.Value.ToString("0.#");
                    AddCue($"{label} {hrs}+ hrs ahead");
                }
            }
        }

        if (cues.Count < 2 && stepTimers is not null)
        {
            var combinedInstructions = string.Join(" ", stepList);
            foreach (var (durationSeconds, label) in stepTimers)
            {
                if (cues.Count >= 2 || durationSeconds < FourHoursSeconds)
                {
                    continue;
                }

                var cleanLabel = label?.Trim() ?? string.Empty;
                var matchesPrep =
                    PrepVerbRegex().IsMatch(cleanLabel)
                    || OvernightOrDayAheadRegex().IsMatch(cleanLabel);

                if (
                    !matchesPrep
                    && !string.IsNullOrWhiteSpace(cleanLabel)
                    && PassiveCookOnlyVerbRegex().IsMatch(cleanLabel)
                )
                {
                    continue;
                }

                if (!matchesPrep && !PrepVerbRegex().IsMatch(combinedInstructions))
                {
                    continue;
                }

                var hours = Math.Max(4, (int)Math.Round(durationSeconds / 3600d));
                var prefix = !string.IsNullOrWhiteSpace(cleanLabel) ? cleanLabel : "Prep";
                AddCue($"{prefix} ({hours}h timer)");
            }
        }

        if (cues.Count < 2 && ingredientNotes is not null)
        {
            foreach (var note in ingredientNotes)
            {
                if (cues.Count >= 2 || string.IsNullOrWhiteSpace(note))
                {
                    continue;
                }

                if (OvernightOrDayAheadRegex().IsMatch(note))
                {
                    var verbMatch = PrepVerbRegex().Match(note);
                    AddCue(
                        verbMatch.Success
                            ? $"{CapitalizeFirst(verbMatch.Groups["verb"].Value)} overnight"
                            : "Prep ingredient overnight"
                    );
                }
            }
        }

        return cues;
    }

    private static decimal? FindFourPlusHourMatch(string text)
    {
        foreach (Match match in LongHourDurationRegex().Matches(text))
        {
            if (decimal.TryParse(match.Groups["min"].Value, out var hrs) && hrs >= 4m)
            {
                return hrs;
            }
        }

        return null;
    }

    private static bool IsDefinitelyPrepVerb(string word)
    {
        return word.StartsWith("marinat", StringComparison.OrdinalIgnoreCase)
            || word.StartsWith("brin", StringComparison.OrdinalIgnoreCase)
            || word.StartsWith("soak", StringComparison.OrdinalIgnoreCase)
            || word.StartsWith("thaw", StringComparison.OrdinalIgnoreCase)
            || word.StartsWith("defrost", StringComparison.OrdinalIgnoreCase)
            || word.StartsWith("chill", StringComparison.OrdinalIgnoreCase)
            || word.StartsWith("refrigerat", StringComparison.OrdinalIgnoreCase)
            || word.StartsWith("proof", StringComparison.OrdinalIgnoreCase)
            || word.StartsWith("ferment", StringComparison.OrdinalIgnoreCase);
    }

    private static string CapitalizeFirst(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }
        return char.ToUpperInvariant(value[0]) + value[1..].ToLowerInvariant();
    }
}
