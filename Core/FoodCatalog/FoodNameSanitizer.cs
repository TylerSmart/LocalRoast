using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using App.Core.Recipes;

namespace App.Core.FoodCatalog;

public sealed record CanonicalFoodExtraction(
    string CanonicalFoodName,
    string CleanDisplayName,
    string? MergedPreparationNote,
    IReadOnlyList<string> ExtractedModifiers
);

public static partial class FoodNameSanitizer
{
    [GeneratedRegex(
        @"^(?:cold|warm|hot|lukewarm|tepid|boiling|iced|ice|chilled|cool|tap|filtered|room-temperature|room temperature)\s+water$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex WaterTemperaturePrefixRegex();

    [GeneratedRegex(
        @"^(?:jumbo|extra[- ]large|large|medium|small)\s+eggs?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex EggSizePrefixRegex();

    [GeneratedRegex(
        @"^(?:jumbo|extra[- ]large|large|medium|small)\s+egg\s+(?<part>whites?|yolks?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex EggPartSizePrefixRegex();

    [GeneratedRegex(
        @"^frozen\s+(?:chopped|diced|sliced|minced|cut|whole)\s+(?<item>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex FrozenPrepPrefixRegex();

    [GeneratedRegex(
        @"^(?<state>jarred|pickled)\s+(?:sliced|chopped|diced|minced|cut|halved)\s+(?<item>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex JarredOrPickledPrepPrefixRegex();

    [GeneratedRegex(
        @"^dried\s+(?:minced|chopped|flaked)\s+(?<item>onions?|garlic)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex DriedPrepPrefixRegex();

    [GeneratedRegex(@"^garlic\s+cloves?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GarlicCloveRegex();

    [GeneratedRegex(
        @"^(?:table|fine)\s+salt$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex TableSaltRegex();

    [GeneratedRegex(
        @"^(?:freshly\s+)?(?:ground|cracked)\s+(?:black\s+)?pepper$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex GroundBlackPepperRegex();

    [GeneratedRegex(
        @"^(?<first>[A-Za-z][A-Za-z -]{1,30}?)\s+or\s+(?:[A-Za-z][A-Za-z -]{1,30}\s+)?(?<noun>oil|shortening|vinegar)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex OrAlternativeFatOrAcidRegex();

    private static readonly HashSet<string> StandaloneFatNames = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "butter",
        "ghee",
        "lard",
        "margarine",
        "shortening",
        "drippings",
    };

    private static readonly HashSet<string> DisallowedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "null",
        "none",
        "n/a",
        "na",
        "undefined",
        "unknown",
        "nil",
        "empty",
        "ingredient",
        "ingredients",
        "food",
        "food item",
        "item",
        "-",
        "--",
        "???",
        "various",
        "optional",
    };

    public static bool IsValidFoodName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var trimmed = name.Trim();
        if (trimmed.Length < 2 && !char.IsLetter(trimmed[0]))
        {
            return false;
        }

        return !DisallowedNames.Contains(trimmed);
    }

    public static string? SanitizeFoodName(string? name)
    {
        if (!IsValidFoodName(name))
        {
            return null;
        }

        return name!.Trim();
    }

    /// <summary>
    /// Strips safe temperature/size/prep modifiers from canonical food names so minor recipe
    /// phrasing (e.g., "cold water", "large egg", "frozen chopped spinach") maps to clean catalog
    /// entries ("water", "egg", "frozen spinach") without altering distinct items like "hot sauce".
    /// </summary>
    public static string NormalizeCanonicalFoodName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var trimmed = name.Trim();
        if (WaterTemperaturePrefixRegex().IsMatch(trimmed))
        {
            return "water";
        }

        if (EggSizePrefixRegex().IsMatch(trimmed))
        {
            return "egg";
        }

        var eggPartMatch = EggPartSizePrefixRegex().Match(trimmed);
        if (eggPartMatch.Success)
        {
            return eggPartMatch
                .Groups["part"]
                .Value.StartsWith("white", StringComparison.OrdinalIgnoreCase)
                ? "egg white"
                : "egg yolk";
        }

        if (GarlicCloveRegex().IsMatch(trimmed))
        {
            return "garlic";
        }

        if (TableSaltRegex().IsMatch(trimmed))
        {
            return "salt";
        }

        if (GroundBlackPepperRegex().IsMatch(trimmed))
        {
            return "black pepper";
        }

        var orAltMatch = OrAlternativeFatOrAcidRegex().Match(trimmed);
        if (orAltMatch.Success)
        {
            var first = orAltMatch.Groups["first"].Value.Trim();
            var noun = orAltMatch.Groups["noun"].Value.Trim();
            if (!string.IsNullOrWhiteSpace(first))
            {
                if (
                    first.EndsWith(" " + noun, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(first, noun, StringComparison.OrdinalIgnoreCase)
                    || StandaloneFatNames.Contains(first)
                )
                {
                    return first;
                }

                return $"{first} {noun}";
            }
        }

        var driedMatch = DriedPrepPrefixRegex().Match(trimmed);
        if (driedMatch.Success)
        {
            return driedMatch
                .Groups["item"]
                .Value.StartsWith("onion", StringComparison.OrdinalIgnoreCase)
                ? "dried onion"
                : "dried garlic";
        }

        var frozenMatch = FrozenPrepPrefixRegex().Match(trimmed);
        if (frozenMatch.Success)
        {
            var inner = frozenMatch.Groups["item"].Value.Trim();
            if (!string.IsNullOrWhiteSpace(inner))
            {
                return $"frozen {inner}";
            }
        }

        var jarredMatch = JarredOrPickledPrepPrefixRegex().Match(trimmed);
        if (jarredMatch.Success)
        {
            var inner = jarredMatch.Groups["item"].Value.Trim();
            if (!string.IsNullOrWhiteSpace(inner))
            {
                return $"{jarredMatch.Groups["state"].Value.ToLowerInvariant()} {inner}";
            }
        }

        return trimmed;
    }

    private static readonly HashSet<string> SkuPrepStripWords = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "minced",
        "chopped",
        "sliced",
        "thin",
        "thinly",
        "thick",
        "thickly",
        "finely",
        "coarsely",
        "roughly",
        "grated",
        "shredded",
        "melted",
        "softened",
        "chilled",
        "cold",
        "warm",
        "warmed",
        "lukewarm",
        "boiling",
        "tap",
        "filtered",
        "room",
        "temperature",
        "fresh",
        "freshly",
        "large",
        "medium",
        "small",
        "jumbo",
        "extra-large",
        "ripe",
        "firm",
        "peeled",
        "unpeeled",
        "seeded",
        "stemmed",
        "cored",
        "hulled",
        "trimmed",
        "halved",
        "quartered",
        "beaten",
        "whisked",
        "sifted",
        "drained",
        "rinsed",
        "scrubbed",
        "divided",
        "packed",
        "cooked",
        "cooled",
        "lean",
        "percent",
        "bone",
        "boneless",
        "bonless",
        "skin",
        "skinless",
        "skiness",
        "untrimmed",
        "squeezed",
        "crumbled",
        "cubed",
        "julienned",
        "thawed",
        "stalk",
        "rib",
        "sprig",
        "floret",
        "wedge",
        "piece",
        "fillet",
        "cut",
    };

    private static readonly HashSet<string> SingularInvariantWords = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "hummus",
        "couscous",
        "asparagus",
        "citrus",
        "molasses",
        "watercress",
        "lemongrass",
        "Swiss",
        "paris",
    };

    private static readonly HashSet<string> DryGroundSpices = new(StringComparer.OrdinalIgnoreCase)
    {
        "cumin",
        "coriander",
        "cinnamon",
        "nutmeg",
        "allspice",
        "cardamom",
        "turmeric",
    };

    private static readonly HashSet<string> FreshPepperCueWords = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "bell",
        "sweet",
        "jalapeno",
        "serrano",
        "poblano",
        "habanero",
        "anaheim",
        "fresno",
        "thai",
        "chile",
        "chili",
        "banana",
        "green",
        "red",
        "yellow",
        "orange",
    };

    private static readonly HashSet<string> NonPlainMilkQualifiers = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "coconut",
        "buttermilk",
        "evaporated",
        "condensed",
        "skim",
        "low",
        "fat",
        "nonfat",
        "almond",
        "oat",
        "soy",
        "rice",
        "cashew",
        "hemp",
        "goat",
        "malted",
        "chocolate",
    };

    private static readonly HashSet<string> NonPlainButterQualifiers = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "salted",
        "cultured",
        "clarified",
        "brown",
        "peanut",
        "almond",
        "cashew",
        "sunflower",
        "apple",
        "pumpkin",
        "cocoa",
        "shea",
    };

    private static readonly HashSet<string> PreservedTomatoKeywords = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "diced",
        "crushed",
        "canned",
        "stewed",
        "paste",
        "sauce",
        "puree",
    };

    private static readonly HashSet<string> FreshTomatoCandidates = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "tomato",
        "plum tomato",
        "cherry tomato",
        "roma tomato",
        "grape tomato",
        "beefsteak tomato",
        "heirloom tomato",
    };

    /// <summary>
    /// Validates whether a matched catalog <see cref="FoodItem"/> name is a true grocery-SKU match
    /// for a raw extracted ingredient, blocking cross-SKU collisions (e.g. heavy cream vs sour cream,
    /// canned diced tomatoes vs fresh tomato, table salt vs kosher salt, or cultivar mismatches).
    /// </summary>
    public static bool IsCompatibleFoodItemMatch(
        string rawIngredientName,
        string? rawUnit,
        string? rawPrepNote,
        string candidateFoodName
    )
    {
        if (
            string.IsNullOrWhiteSpace(rawIngredientName)
            || string.IsNullOrWhiteSpace(candidateFoodName)
        )
        {
            return false;
        }

        if (
            Regex.IsMatch(
                candidateFoodName.Trim(),
                @"^eggs?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            )
            && Regex.IsMatch(
                rawIngredientName,
                @"\b(?:yolks?|whites?)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            )
        )
        {
            return false;
        }

        var rawNormFull = NormalizeAsciiLowerPhrase(rawIngredientName);
        var prepNormFull = NormalizeAsciiLowerPhrase(rawPrepNote);
        var combinedNormFull = string.IsNullOrEmpty(prepNormFull)
            ? rawNormFull
            : $"{rawNormFull} {prepNormFull}";
        var candNormFull = NormalizeAsciiLowerPhrase(candidateFoodName);
        var unitNorm = rawUnit?.Trim().ToLowerInvariant() ?? string.Empty;

        var rawTokensPre = SingularizeTokens(
            rawNormFull.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        );
        var candTokensPre = SingularizeTokens(
            candNormFull.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        );
        var combinedTokensPre = SingularizeTokens(
            combinedNormFull.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        );

        var rawIsContainer = unitNorm is "can" or "jar" or "tube";
        var rawHasTomato = rawTokensPre.Contains("tomato");
        var candHasTomato = candTokensPre.Contains("tomato");
        if (rawHasTomato || candHasTomato)
        {
            var rawIsPreservedTomato =
                (rawHasTomato && rawIsContainer)
                || rawTokensPre.Any(t => PreservedTomatoKeywords.Contains(t))
                || rawNormFull.Contains("sun dried tomato", StringComparison.Ordinal)
                || rawNormFull.Contains("fire roasted tomato", StringComparison.Ordinal)
                || rawNormFull.Contains("whole peeled tomato", StringComparison.Ordinal);
            var candIsPreservedTomato =
                candTokensPre.Any(t => PreservedTomatoKeywords.Contains(t))
                || candNormFull.Contains("sun dried tomato", StringComparison.Ordinal)
                || candNormFull.Contains("fire roasted tomato", StringComparison.Ordinal)
                || candNormFull.Contains("whole peeled tomato", StringComparison.Ordinal);

            if (
                rawIsPreservedTomato
                && (
                    FreshTomatoCandidates.Contains(string.Join(' ', candTokensPre))
                    || !candIsPreservedTomato
                )
            )
            {
                return false;
            }

            if (candIsPreservedTomato && !rawIsPreservedTomato)
            {
                return false;
            }
        }

        var rawSigWords = BuildSignificantWordSet(
            rawTokensPre,
            combinedTokensPre,
            unitNorm,
            applyContextualRawRules: true
        );
        var candSigWords = BuildSignificantWordSet(
            candTokensPre,
            candTokensPre,
            string.Empty,
            applyContextualRawRules: false
        );

        if (rawSigWords.Count == 0 || candSigWords.Count == 0)
        {
            return false;
        }

        if (rawSigWords.SetEquals(candSigWords))
        {
            return true;
        }

        // Unqualified "butter" (or "butter, unsalted") matches "unsalted butter"; never salted -> unsalted.
        if (
            rawSigWords.Count == 1
            && rawSigWords.Contains("butter")
            && candSigWords.Count == 2
            && candSigWords.Contains("unsalted")
            && candSigWords.Contains("butter")
            && !combinedTokensPre.Any(t => NonPlainButterQualifiers.Contains(t))
        )
        {
            return true;
        }

        // Unqualified "milk" matches "whole milk"; never coconut/buttermilk/skim/plant milks -> whole milk.
        if (
            rawSigWords.Count == 1
            && rawSigWords.Contains("milk")
            && candSigWords.Count == 2
            && candSigWords.Contains("whole")
            && candSigWords.Contains("milk")
            && !combinedTokensPre.Any(t => NonPlainMilkQualifiers.Contains(t))
        )
        {
            return true;
        }

        // Ground dry spices: e.g., "cumin" (prep "ground") <-> "ground cumin" or "cumin".
        if (
            AllowDrySpiceGroundEquivalence(rawSigWords, candSigWords, combinedTokensPre)
            || AllowDrySpiceGroundEquivalence(candSigWords, rawSigWords, candTokensPre)
        )
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Builds a clean singular canonical grocery name when an incompatible Stage 3 catalog match
    /// is rejected, preserving cultivar/variety modifiers while stripping pure prep/cut terms.
    /// </summary>
    public static string NormalizeRejectedFallbackFoodName(
        string rawName,
        string? rawUnit,
        string? rawPrepNote
    )
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        var trimmed = rawName.Trim();
        var tokens = Regex
            .Split(trimmed, @"\s+")
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToList();

        var hasTomatoOrPepper = tokens.Any(t =>
        {
            var s = SingularizeFoodWord(t.ToLowerInvariant().Trim(',', ';', '.'));
            return s is "tomato" or "pepper";
        });
        var hasWater = tokens.Any(t => t.Equals("water", StringComparison.OrdinalIgnoreCase));
        var hasGarlicOrShallot = tokens.Any(t =>
        {
            var s = SingularizeFoodWord(t.ToLowerInvariant().Trim(',', ';', '.'));
            return s is "garlic" or "shallot";
        });

        // Strip leading numeric percent like "85% lean ..."
        if (tokens.Count > 1 && Regex.IsMatch(tokens[0], @"^\d+%?$", RegexOptions.CultureInvariant))
        {
            tokens.RemoveAt(0);
        }

        var kept = new List<string>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            var rawTok = tokens[i];
            var strippedLower = StripDiacritics(rawTok.ToLowerInvariant()).Trim(',', ';', '.');
            if (
                IsStrippablePrepToken(
                    strippedLower,
                    hasTomatoOrPepper,
                    hasWater,
                    hasGarlicOrShallot
                )
            )
            {
                continue;
            }

            if (
                i > 0
                && strippedLower == "clove"
                && tokens.Any(t =>
                    SingularizeFoodWord(StripDiacritics(t.ToLowerInvariant()))
                        is "garlic"
                            or "shallot"
                )
            )
            {
                continue;
            }

            kept.Add(rawTok);
        }

        if (kept.Count == 0)
        {
            kept.AddRange(tokens);
        }

        // Singularize the final head word when plural (e.g. "Yukon Gold potatoes" -> "Yukon Gold potato").
        if (kept.Count > 0)
        {
            var last = kept[^1];
            var singLast = SingularizeFoodWord(last);
            if (!string.Equals(last.ToLowerInvariant(), singLast, StringComparison.Ordinal))
            {
                kept[^1] =
                    char.IsUpper(last[0]) && singLast.Length > 0 && char.IsLower(singLast[0])
                        ? char.ToUpperInvariant(singLast[0]) + singLast[1..]
                        : singLast;
            }
        }

        var result = string.Join(' ', kept).Trim();

        // Fold explicit "dried" from prepNote onto herbs/spices when absent from name.
        if (
            !string.IsNullOrWhiteSpace(rawPrepNote)
            && Regex.IsMatch(
                rawPrepNote,
                @"\bdried\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            )
            && !Regex.IsMatch(
                result,
                @"\bdried\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            )
            && !result.Contains("sun-dried", StringComparison.OrdinalIgnoreCase)
            && !result.Contains("freeze-dried", StringComparison.OrdinalIgnoreCase)
        )
        {
            result = $"dried {result}";
        }

        return NormalizeCanonicalFoodName(result);
    }

    private static bool AllowDrySpiceGroundEquivalence(
        HashSet<string> withGround,
        HashSet<string> withoutGround,
        List<string> combinedTokens
    )
    {
        if (withGround.Count != 2 || withoutGround.Count != 1 || !withGround.Contains("ground"))
        {
            return false;
        }

        var spice = withoutGround.First();
        if (DryGroundSpices.Contains(spice))
        {
            return withGround.Contains(spice);
        }

        if (spice is "ginger" or "clove")
        {
            return withGround.Contains(spice) && combinedTokens.Contains("ground");
        }

        return false;
    }

    private static HashSet<string> BuildSignificantWordSet(
        List<string> singularTokens,
        List<string> combinedSingularTokens,
        string unitNorm,
        bool applyContextualRawRules,
        bool canonicalizeSynonyms = true
    )
    {
        var hasTomatoOrRedPepper =
            singularTokens.Contains("tomato")
            || (singularTokens.Contains("red") && singularTokens.Contains("pepper"));
        var hasWater = singularTokens.Contains("water");
        var hasGarlicOrShallot =
            singularTokens.Contains("garlic") || singularTokens.Contains("shallot");
        var hasBay = singularTokens.Contains("bay");

        // Apply multi-word grocery synonyms BEFORE stripping "fresh"/"leaf".
        var working = canonicalizeSynonyms
            ? CanonicalizeMultiWordPhraseTokens(singularTokens)
            : singularTokens;

        var hasGroundMeat =
            working.Contains("ground")
            && working.Any(w =>
                w is "beef" or "turkey" or "pork" or "chicken" or "lamb" or "veal" or "meat"
            );

        // Strip prep/size/cut words.
        var filtered = new List<string>(working.Count);
        for (var i = 0; i < working.Count; i++)
        {
            var tok = working[i];
            if (
                tok.All(char.IsDigit)
                && (
                    working.Contains("percent")
                    || working.Contains("lean")
                    || hasGroundMeat
                    || working.Contains("beef")
                    || working.Contains("turkey")
                    || working.Contains("pork")
                )
            )
            {
                continue;
            }
            if (hasBay && tok == "leaf")
            {
                filtered.Add(tok);
                continue;
            }
            if (tok == "leaf" && filtered.Count > 0)
            {
                continue;
            }
            if (tok == "clove" && hasGarlicOrShallot)
            {
                continue;
            }
            if (tok is "bone" or "skin" && i + 1 < working.Count && working[i + 1] is "in" or "on")
            {
                i++;
                continue;
            }
            if (tok is "in" or "on" && i > 0 && working[i - 1] is "bone" or "skin")
            {
                continue;
            }
            if (IsStrippablePrepToken(tok, hasTomatoOrRedPepper, hasWater, hasGarlicOrShallot))
            {
                continue;
            }
            filtered.Add(tok);
        }

        var phrase = string.Join(' ', filtered);
        if (applyContextualRawRules)
        {
            if (phrase == "pepper")
            {
                var hasFreshCue = combinedSingularTokens.Any(t => FreshPepperCueWords.Contains(t));
                var hasSpiceCue =
                    combinedSingularTokens.Any(t =>
                        t is "ground" or "cracked" or "black" or "coarse" or "freshly"
                    )
                    || unitNorm
                        is ""
                            or "tsp"
                            or "teaspoon"
                            or "tbsp"
                            or "tablespoon"
                            or "pinch"
                            or "dash";
                if (!hasFreshCue && hasSpiceCue)
                {
                    filtered = ["black", "pepper"];
                }
            }
            else if (
                combinedSingularTokens.Contains("dried")
                && !filtered.Contains("dried")
                && !phrase.Contains("sun dried", StringComparison.Ordinal)
                && !phrase.Contains("freeze dried", StringComparison.Ordinal)
            )
            {
                filtered.Add("dried");
            }
            else if (
                combinedSingularTokens.Contains("unsalted")
                && phrase == "butter"
                && !filtered.Contains("unsalted")
            )
            {
                filtered.Add("unsalted");
            }
            else if (
                combinedSingularTokens.Contains("whole")
                && phrase == "milk"
                && !filtered.Contains("whole")
            )
            {
                filtered.Add("whole");
            }
            else if (
                (
                    combinedSingularTokens.Contains("ground")
                    || combinedSingularTokens.Contains("clove")
                )
                && phrase == "clove"
                && combinedSingularTokens.Contains("ground")
                && !filtered.Contains("ground")
            )
            {
                filtered.Add("ground");
            }
        }

        return filtered.ToHashSet(StringComparer.Ordinal);
    }

    private static List<string> CanonicalizeMultiWordPhraseTokens(List<string> tokens)
    {
        var phrase = string.Join(' ', tokens);
        phrase = phrase switch
        {
            "scallion" or "spring onion" => "green onion",
            "garbanzo bean" or "garbanzo" => "chickpea",
            "confectioner sugar" or "confectioners sugar" or "icing sugar" => "powdered sugar",
            "granulated sugar" or "white sugar" => "sugar",
            "table salt" or "fine salt" => "salt",
            "heavy whipping cream" or "whipping cream" => "heavy cream",
            "unbleached all purpose flour" or "all purpose flour" or "plain flour" =>
                "all purpose flour",
            "fresh coriander" or "coriander leaf" => "cilantro",
            "prawn" => "shrimp",
            _ => phrase,
        };

        phrase = Regex.Replace(
            phrase,
            @"\bunbleached all purpose flour\b",
            "all purpose flour",
            RegexOptions.CultureInvariant
        );
        phrase = Regex.Replace(
            phrase,
            @"\bconfectioner'?s sugar\b",
            "powdered sugar",
            RegexOptions.CultureInvariant
        );
        phrase = Regex.Replace(
            phrase,
            @"\bgarbanzo bean\b",
            "chickpea",
            RegexOptions.CultureInvariant
        );

        return phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static bool IsStrippablePrepToken(
        string tokenLower,
        bool hasTomatoOrRedPepper,
        bool hasWater,
        bool hasGarlicOrShallot
    )
    {
        if (string.IsNullOrWhiteSpace(tokenLower))
        {
            return true;
        }

        if (tokenLower.Contains('-'))
        {
            var parts = tokenLower.Split('-', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length > 0
                && parts.All(p => SkuPrepStripWords.Contains(p) || p is "in" or "on")
            )
            {
                return true;
            }
            return false;
        }

        if (SkuPrepStripWords.Contains(tokenLower))
        {
            return true;
        }

        if (hasWater && tokenLower is "hot" or "ice" or "iced" or "cool")
        {
            return true;
        }

        if (!hasTomatoOrRedPepper && tokenLower is "diced" or "crushed")
        {
            return true;
        }

        if (hasGarlicOrShallot && tokenLower == "clove")
        {
            return true;
        }

        return false;
    }

    private static string NormalizeAsciiLowerPhrase(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var ascii = StripDiacritics(raw.Trim().ToLowerInvariant());
        ascii = Regex.Replace(ascii, @"['’]s\b", "", RegexOptions.CultureInvariant);
        var cleaned = Regex.Replace(ascii, @"[^a-z0-9\s]+", " ", RegexOptions.CultureInvariant);
        return Regex.Replace(cleaned, @"\s+", " ", RegexOptions.CultureInvariant).Trim();
    }

    private static string StripDiacritics(string text)
    {
        var formD = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static List<string> SingularizeTokens(IEnumerable<string> tokens) =>
        tokens.Select(SingularizeFoodWord).ToList();

    private static string SingularizeFoodWord(string word)
    {
        if (string.IsNullOrWhiteSpace(word))
        {
            return string.Empty;
        }

        var lower = StripDiacritics(word.Trim().ToLowerInvariant());
        if (SingularInvariantWords.Contains(lower))
        {
            return lower;
        }

        return lower switch
        {
            "leaves" => "leaf",
            "loaves" => "loaf",
            "halves" => "half",
            "knives" => "knife",
            "wives" => "wife",
            "confectioners" => "confectioners",
            _ => RecipeUnitAndSectionHelpers.Singularize(lower),
        };
    }

    private static readonly Dictionary<string, string> TrimTypoCorrections = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["skiness"] = "skinless",
        ["bonless"] = "boneless",
    };

    private static readonly HashSet<string> ExtractablePrepWords = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "boneless",
        "bonless",
        "skinless",
        "skiness",
        "bone-in",
        "skin-on",
        "untrimmed",
        "trimmed",
        "minced",
        "chopped",
        "sliced",
        "grated",
        "shredded",
        "melted",
        "softened",
        "cooled",
        "chilled",
        "warmed",
        "peeled",
        "unpeeled",
        "seeded",
        "stemmed",
        "cored",
        "hulled",
        "halved",
        "quartered",
        "beaten",
        "whisked",
        "sifted",
        "drained",
        "rinsed",
        "scrubbed",
        "divided",
        "packed",
        "squeezed",
        "crumbled",
        "cubed",
        "julienned",
        "thawed",
        "cooked",
        "toasted",
        "diced",
        "crushed",
    };

    private static readonly HashSet<string> PrepModifierAdverbs = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "finely",
        "coarsely",
        "roughly",
        "thinly",
        "thickly",
        "lightly",
        "freshly",
        "very",
    };

    private static readonly HashSet<string> SilentCanonicalSizeWords = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "large",
        "medium",
        "small",
        "jumbo",
        "extra-large",
    };

    private static readonly HashSet<string> FreshProtectedFollowWords = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "pasta",
        "mozzarella",
        "noodle",
        "noodles",
        "tortellini",
        "ravioli",
        "ramen",
        "udon",
        "yeast",
    };

    [GeneratedRegex(
        @"^(?<pct>\d{2})\s*(?:%|percent)\s+lean\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex LeadingFatPercentLeanRegex();

    [GeneratedRegex(
        @"\b(?<pct>\d{2})\s*(?:%|percent)\s+lean\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex FatPercentLeanRegex();

    [GeneratedRegex(
        @"\b(?<ratio>(?:7[035]|8[05]|9[035])\s*/\s*(?:[0-3]?[0-9]))\b",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex FatSlashRatioRegex();

    [GeneratedRegex(
        @"^(?:at\s+room\s+temperature|room[- ]temperature)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex LeadingRoomTempRegex();

    [GeneratedRegex(@"\s*\((?<inner>[^()]+)\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingParenClauseRegex();

    [GeneratedRegex(@"\s*,\s*(?<clause>[^,]+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingCommaClauseRegex();

    /// <summary>
    /// Separates leaked kitchen prep, butcher-trim, OCR trim typo, and fat-percentage qualifiers
    /// from an ingredient name into <see cref="CanonicalFoodExtraction.MergedPreparationNote" />,
    /// producing a clean recipe display name and singularized canonical grocery item name.
    /// </summary>
    public static CanonicalFoodExtraction ExtractCanonicalFoodAndModifiers(
        string? rawName,
        string? rawUnit = null,
        string? rawPrepNote = null
    )
    {
        var existingPrep = RecipeUnitAndSectionHelpers.CleanPreparationNote(rawPrepNote, 200);
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return new CanonicalFoodExtraction(string.Empty, string.Empty, existingPrep, []);
        }

        var working = Regex.Replace(rawName.Trim(), @"\s+", " ", RegexOptions.CultureInvariant);
        var lowerFull = StripDiacritics(working.ToLowerInvariant());
        var hasTomato = Regex.IsMatch(
            lowerFull,
            @"\btomato(?:es)?\b",
            RegexOptions.CultureInvariant
        );
        var hasPepperOrChile = Regex.IsMatch(
            lowerFull,
            @"\b(?:peppers?|chiles?|chilis?)\b",
            RegexOptions.CultureInvariant
        );
        var hasWater = Regex.IsMatch(lowerFull, @"\bwater\b", RegexOptions.CultureInvariant);
        var hasIceCubes = Regex.IsMatch(
            lowerFull,
            @"\bice\s+cubes?\b",
            RegexOptions.CultureInvariant
        );
        var isToastedSesame = lowerFull.Contains("sesame", StringComparison.Ordinal);
        var isGroundMeat = Regex.IsMatch(
            lowerFull,
            @"\bground\s+(?:beef|turkey|pork|chicken|lamb|veal|meat)\b",
            RegexOptions.CultureInvariant
        );
        var isPreservedTomato =
            hasTomato
            && (
                string.Equals(rawUnit?.Trim(), "can", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rawUnit?.Trim(), "jar", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rawUnit?.Trim(), "tube", StringComparison.OrdinalIgnoreCase)
                || PreservedTomatoKeywords.Any(k =>
                    Regex.IsMatch(
                        lowerFull,
                        $@"\b{Regex.Escape(k)}\b",
                        RegexOptions.CultureInvariant
                    )
                )
            );

        var extractedModifiers = new List<string>();
        var trailingModifiers = new List<string>();

        // 1. Peel trailing pure-modifier parenthetical/comma clauses (e.g. "chicken breasts, boneless and skinless").
        var changedTrailing = true;
        while (changedTrailing)
        {
            changedTrailing = false;

            var parenMatch = TrailingParenClauseRegex().Match(working);
            if (parenMatch.Success)
            {
                var before = working[..parenMatch.Index].Trim();
                if (
                    !string.IsNullOrWhiteSpace(before)
                    && TryParsePureModifierClause(
                        parenMatch.Groups["inner"].Value,
                        isPreservedTomato,
                        hasPepperOrChile,
                        hasWater,
                        hasIceCubes,
                        isToastedSesame,
                        isGroundMeat,
                        out var clauseMods
                    )
                )
                {
                    trailingModifiers.InsertRange(0, clauseMods);
                    working = before;
                    changedTrailing = true;
                    continue;
                }
            }

            var commaMatch = TrailingCommaClauseRegex().Match(working);
            if (commaMatch.Success)
            {
                var before = working[..commaMatch.Index].Trim();
                if (
                    !string.IsNullOrWhiteSpace(before)
                    && TryParsePureModifierClause(
                        commaMatch.Groups["clause"].Value,
                        isPreservedTomato,
                        hasPepperOrChile,
                        hasWater,
                        hasIceCubes,
                        isToastedSesame,
                        isGroundMeat,
                        out var clauseMods
                    )
                )
                {
                    trailingModifiers.InsertRange(0, clauseMods);
                    working = before;
                    changedTrailing = true;
                }
            }
        }

        // 2. Scan leading/inline modifiers from left to right.
        var cleanBase = StripInlineModifiers(
            working,
            isPreservedTomato,
            hasPepperOrChile,
            hasWater,
            hasIceCubes,
            isToastedSesame,
            isGroundMeat,
            out var inlineMods
        );

        extractedModifiers.AddRange(inlineMods);
        extractedModifiers.AddRange(trailingModifiers);

        var cleanDisplayName = string.IsNullOrWhiteSpace(cleanBase) ? working : cleanBase;
        var canonicalName = BuildCanonicalNameFromDisplay(cleanDisplayName);

        var mergedPrep = MergeModifiersWithPreparationNote(extractedModifiers, existingPrep);

        return new CanonicalFoodExtraction(
            CanonicalFoodName: canonicalName,
            CleanDisplayName: cleanDisplayName,
            MergedPreparationNote: mergedPrep,
            ExtractedModifiers: extractedModifiers
        );
    }

    /// <summary>
    /// Returns true only when <paramref name="candidateAlias" /> is a clean lexical synonym of
    /// <paramref name="canonicalTargetName" /> (e.g. "scallion" -> "green onion"), rejecting
    /// prep/trim/fat-% variants, OCR typos, plurals, and unsplit "or" alternatives.
    /// </summary>
    public static bool IsTrueSynonymCandidate(string? candidateAlias, string? canonicalTargetName)
    {
        if (
            string.IsNullOrWhiteSpace(candidateAlias)
            || string.IsNullOrWhiteSpace(canonicalTargetName)
            || !IsValidFoodName(candidateAlias)
        )
        {
            return false;
        }

        var trimmedAlias = candidateAlias.Trim();
        var trimmedTarget = canonicalTargetName.Trim();
        if (
            trimmedAlias.Length > 80
            || trimmedAlias.Any(char.IsDigit)
            || trimmedAlias.IndexOfAny(['%', '/', '(', ')', ',', ';']) >= 0
            || Regex.IsMatch(
                trimmedAlias,
                @"\bor\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            )
        )
        {
            return false;
        }

        var aliasWordsRaw = trimmedAlias.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (aliasWordsRaw.Any(w => TrimTypoCorrections.ContainsKey(w.Trim(',', ';', '.'))))
        {
            return false;
        }

        var extraction = ExtractCanonicalFoodAndModifiers(trimmedAlias);
        if (extraction.ExtractedModifiers.Count > 0)
        {
            return false;
        }

        var aliasNorm = NormalizeAsciiLowerPhrase(trimmedAlias);
        var targetNorm = NormalizeAsciiLowerPhrase(trimmedTarget);
        if (
            string.IsNullOrWhiteSpace(aliasNorm)
            || string.Equals(aliasNorm, targetNorm, StringComparison.Ordinal)
        )
        {
            return false;
        }

        var aliasTokens = SingularizeTokens(
            aliasNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        );
        var targetTokens = SingularizeTokens(
            targetNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        );

        var aliasSigNoSyn = BuildSignificantWordSet(
            aliasTokens,
            aliasTokens,
            string.Empty,
            applyContextualRawRules: false,
            canonicalizeSynonyms: false
        );
        var targetSigNoSyn = BuildSignificantWordSet(
            targetTokens,
            targetTokens,
            string.Empty,
            applyContextualRawRules: false,
            canonicalizeSynonyms: false
        );

        if (aliasSigNoSyn.Count == 0 || aliasSigNoSyn.SetEquals(targetSigNoSyn))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Computes clean <c>DisplayName</c> and <c>PreparationNote</c> edits for a recipe ingredient
    /// when merging <paramref name="sourceFoodName" /> into <paramref name="targetCanonicalName" />,
    /// ensuring stripped trim/prep qualifiers from both the ingredient name and merged catalog item
    /// are preserved in <c>PreparationNote</c>.
    /// </summary>
    public static (
        string ProposedDisplayName,
        string? ProposedPreparationNote,
        bool HasChanges
    ) PlanIngredientCleanupForMerge(
        string currentDisplayName,
        string? currentPrepNote,
        string? originalRawText,
        string? sourceFoodName,
        string targetCanonicalName
    )
    {
        var cleanCurrentDisplay = currentDisplayName?.Trim() ?? string.Empty;
        var cleanCurrentPrep = RecipeUnitAndSectionHelpers.CleanPreparationNote(
            currentPrepNote,
            200
        );

        var displayExtraction = ExtractCanonicalFoodAndModifiers(
            cleanCurrentDisplay,
            null,
            cleanCurrentPrep
        );
        var proposedDisplay = string.IsNullOrWhiteSpace(displayExtraction.CleanDisplayName)
            ? cleanCurrentDisplay
            : displayExtraction.CleanDisplayName;
        if (proposedDisplay.Length > 200)
        {
            proposedDisplay = proposedDisplay[..200].TrimEnd();
        }

        var extraSourceMods = new List<string>();
        if (
            !string.IsNullOrWhiteSpace(sourceFoodName)
            && !string.Equals(
                sourceFoodName.Trim(),
                targetCanonicalName.Trim(),
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            var sourceExtraction = ExtractCanonicalFoodAndModifiers(sourceFoodName, null, null);
            var trimConflictContext =
                $"{displayExtraction.MergedPreparationNote} {originalRawText}";
            foreach (var mod in sourceExtraction.ExtractedModifiers)
            {
                if (
                    !HasConflictingModifier(
                        mod,
                        trimConflictContext,
                        displayExtraction.MergedPreparationNote
                    )
                )
                {
                    extraSourceMods.Add(mod);
                }
            }
        }

        var combinedMods = new List<string>(
            displayExtraction.ExtractedModifiers.Count + extraSourceMods.Count
        );
        combinedMods.AddRange(displayExtraction.ExtractedModifiers);
        foreach (var mod in extraSourceMods)
        {
            if (
                !combinedMods.Any(existing =>
                    string.Equals(existing, mod, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                combinedMods.Add(mod);
            }
        }

        var proposedPrep = MergeModifiersWithPreparationNote(combinedMods, cleanCurrentPrep);
        var hasChanges =
            !string.Equals(proposedDisplay, cleanCurrentDisplay, StringComparison.Ordinal)
            || !string.Equals(proposedPrep, cleanCurrentPrep, StringComparison.Ordinal);

        return (proposedDisplay, proposedPrep, hasChanges);
    }

    private static bool HasConflictingModifier(
        string modifier,
        string? trimContext,
        string? existingPrepContext
    )
    {
        var lowerMod = modifier.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(trimContext))
        {
            var lowerTrimCtx = trimContext.ToLowerInvariant();
            if (
                lowerMod == "boneless"
                && Regex.IsMatch(lowerTrimCtx, @"\bbone[- ]in\b", RegexOptions.CultureInvariant)
            )
            {
                return true;
            }
            if (
                lowerMod == "bone-in"
                && Regex.IsMatch(lowerTrimCtx, @"\bboneless\b", RegexOptions.CultureInvariant)
            )
            {
                return true;
            }
            if (
                lowerMod == "skinless"
                && Regex.IsMatch(lowerTrimCtx, @"\bskin[- ]on\b", RegexOptions.CultureInvariant)
            )
            {
                return true;
            }
            if (
                lowerMod == "skin-on"
                && Regex.IsMatch(lowerTrimCtx, @"\bskinless\b", RegexOptions.CultureInvariant)
            )
            {
                return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(existingPrepContext))
        {
            var lowerPrepCtx = existingPrepContext.ToLowerInvariant();
            if (
                (FatPercentLeanRegex().IsMatch(lowerMod) || FatSlashRatioRegex().IsMatch(lowerMod))
                && (
                    FatPercentLeanRegex().IsMatch(lowerPrepCtx)
                    || FatSlashRatioRegex().IsMatch(lowerPrepCtx)
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParsePureModifierClause(
        string clause,
        bool isPreservedTomato,
        bool hasPepperOrChile,
        bool hasWater,
        bool hasIceCubes,
        bool isToastedSesame,
        bool isGroundMeat,
        out List<string> modifiers
    )
    {
        modifiers = [];
        if (string.IsNullOrWhiteSpace(clause))
        {
            return false;
        }

        var subParts = Regex
            .Split(
                clause,
                @"\s*(?:,|;|\band\b)\s*",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            )
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();

        if (subParts.Count == 0)
        {
            return false;
        }

        foreach (var part in subParts)
        {
            var remainder = StripInlineModifiers(
                part,
                isPreservedTomato,
                hasPepperOrChile,
                hasWater,
                hasIceCubes,
                isToastedSesame,
                isGroundMeat,
                out var partMods
            );

            if (!string.IsNullOrWhiteSpace(remainder) || partMods.Count == 0)
            {
                modifiers.Clear();
                return false;
            }

            modifiers.AddRange(partMods);
        }

        return modifiers.Count > 0;
    }

    private static string StripInlineModifiers(
        string input,
        bool isPreservedTomato,
        bool hasPepperOrChile,
        bool hasWater,
        bool hasIceCubes,
        bool isToastedSesame,
        bool isGroundMeat,
        out List<string> extractedModifiers
    )
    {
        extractedModifiers = [];
        var rawTokens = input.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var keptTokens = new List<string>(rawTokens.Count);
        var lastWasRemovedModifier = false;
        var i = 0;

        while (i < rawTokens.Count)
        {
            var remainingSlice = string.Join(' ', rawTokens.Skip(i));

            // 1. Fat/lean percentage: "85% lean" / "85 percent lean"
            var fatPctMatch = LeadingFatPercentLeanRegex().Match(remainingSlice);
            if (
                fatPctMatch.Success
                && (
                    isGroundMeat
                    || remainingSlice.Contains("lean", StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                var pct = fatPctMatch.Groups["pct"].Value;
                extractedModifiers.Add($"{pct}% lean");
                var matchedWordCount = fatPctMatch
                    .Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Length;
                i += matchedWordCount;
                lastWasRemovedModifier = true;
                continue;
            }

            // 2. Fat slash ratio on ground meat: "80/20"
            var tok = rawTokens[i];
            var tokTrimmed = tok.Trim(',', ';');
            if (
                isGroundMeat
                && FatSlashRatioRegex().IsMatch(tokTrimmed)
                && !tokTrimmed.Contains('-')
            )
            {
                extractedModifiers.Add(tokTrimmed);
                i++;
                lastWasRemovedModifier = true;
                continue;
            }

            // 3. "at room temperature" / "room-temperature" / "room temperature" (not on water)
            if (!hasWater)
            {
                var roomMatch = LeadingRoomTempRegex().Match(remainingSlice);
                if (roomMatch.Success)
                {
                    extractedModifiers.Add(roomMatch.Value.Trim().ToLowerInvariant());
                    var matchedWordCount = roomMatch
                        .Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Length;
                    i += matchedWordCount;
                    lastWasRemovedModifier = true;
                    continue;
                }
            }

            // 4. Bare "lean" on ground meat
            if (
                isGroundMeat
                && string.Equals(tokTrimmed, "lean", StringComparison.OrdinalIgnoreCase)
            )
            {
                extractedModifiers.Add("lean");
                i++;
                lastWasRemovedModifier = true;
                continue;
            }

            // 5. Adverb + extractable prep participle ("finely chopped", "thinly sliced", "freshly squeezed")
            var lowerTok = StripDiacritics(tokTrimmed.ToLowerInvariant());
            if (PrepModifierAdverbs.Contains(lowerTok) && i + 1 < rawTokens.Count)
            {
                var nextTrimmed = rawTokens[i + 1].Trim(',', ';');
                var nextLower = StripDiacritics(nextTrimmed.ToLowerInvariant());
                if (
                    CanExtractSinglePrepToken(
                        nextLower,
                        isPreservedTomato,
                        hasPepperOrChile,
                        hasWater,
                        hasIceCubes,
                        isToastedSesame
                    )
                )
                {
                    var normalizedNext = TrimTypoCorrections.TryGetValue(nextLower, out var corr)
                        ? corr
                        : nextLower;
                    extractedModifiers.Add($"{lowerTok} {normalizedNext}");
                    i += 2;
                    lastWasRemovedModifier = true;
                    continue;
                }
            }

            // 6. Conjunction "and" bridging two extracted modifiers ("boneless and skinless")
            if (
                lastWasRemovedModifier
                && string.Equals(lowerTok, "and", StringComparison.Ordinal)
                && i + 1 < rawTokens.Count
            )
            {
                var lookaheadSlice = string.Join(' ', rawTokens.Skip(i + 1));
                var nextTrimmed = rawTokens[i + 1].Trim(',', ';');
                var nextLower = StripDiacritics(nextTrimmed.ToLowerInvariant());
                var nextIsModifier =
                    CanExtractSinglePrepToken(
                        nextLower,
                        isPreservedTomato,
                        hasPepperOrChile,
                        hasWater,
                        hasIceCubes,
                        isToastedSesame
                    )
                    || (
                        PrepModifierAdverbs.Contains(nextLower)
                        && i + 2 < rawTokens.Count
                        && CanExtractSinglePrepToken(
                            StripDiacritics(rawTokens[i + 2].Trim(',', ';').ToLowerInvariant()),
                            isPreservedTomato,
                            hasPepperOrChile,
                            hasWater,
                            hasIceCubes,
                            isToastedSesame
                        )
                    )
                    || LeadingRoomTempRegex().IsMatch(lookaheadSlice)
                    || (isGroundMeat && LeadingFatPercentLeanRegex().IsMatch(lookaheadSlice));
                if (nextIsModifier)
                {
                    i++;
                    continue;
                }
            }

            // 7. Single extractable prep/trim modifier token
            if (
                CanExtractSinglePrepToken(
                    lowerTok,
                    isPreservedTomato,
                    hasPepperOrChile,
                    hasWater,
                    hasIceCubes,
                    isToastedSesame
                )
            )
            {
                var normalized = TrimTypoCorrections.TryGetValue(lowerTok, out var corrected)
                    ? corrected
                    : lowerTok;
                extractedModifiers.Add(normalized);
                i++;
                lastWasRemovedModifier = true;
                continue;
            }

            keptTokens.Add(tok);
            i++;
            lastWasRemovedModifier = false;
        }

        if (keptTokens.Count == 0)
        {
            return string.Empty;
        }

        var result = string.Join(' ', keptTokens).Trim().Trim(',', ';').Trim();
        result = Regex.Replace(result, @"\s+,", ",", RegexOptions.CultureInvariant);
        result = Regex.Replace(result, @"\s{2,}", " ", RegexOptions.CultureInvariant);
        return result;
    }

    private static bool CanExtractSinglePrepToken(
        string lowerTok,
        bool isPreservedTomato,
        bool hasPepperOrChile,
        bool hasWater,
        bool hasIceCubes,
        bool isToastedSesame
    )
    {
        if (string.IsNullOrWhiteSpace(lowerTok) || !ExtractablePrepWords.Contains(lowerTok))
        {
            return false;
        }

        if (lowerTok == "diced" && isPreservedTomato)
        {
            return false;
        }
        if (lowerTok == "crushed" && (isPreservedTomato || hasPepperOrChile))
        {
            return false;
        }
        if (lowerTok == "toasted" && isToastedSesame)
        {
            return false;
        }
        if (lowerTok == "cubed" && hasIceCubes)
        {
            return false;
        }
        if (hasWater && lowerTok is "chilled" or "warmed" or "cooled")
        {
            return false;
        }

        return true;
    }

    private static string BuildCanonicalNameFromDisplay(string cleanDisplayName)
    {
        var normalized = NormalizeCanonicalFoodName(cleanDisplayName);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return string.Empty;
        }

        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var lowerTokens = tokens
            .Select(t => StripDiacritics(t.ToLowerInvariant()).Trim(',', ';', '.'))
            .ToList();

        var hasBay = lowerTokens.Contains("bay");
        var hasGarlicOrShallot = lowerTokens.Contains("garlic") || lowerTokens.Contains("shallot");
        var hasCelery = lowerTokens.Contains("celery");
        var hasCurd = lowerTokens.Contains("curd");

        var kept = new List<string>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            var raw = tokens[i];
            var lower = lowerTokens[i];

            if (SilentCanonicalSizeWords.Contains(lower))
            {
                if (lower == "small" && hasCurd)
                {
                    kept.Add(raw);
                }
                continue;
            }

            if (lower is "fresh" or "freshly")
            {
                var nextLower = i + 1 < lowerTokens.Count ? lowerTokens[i + 1] : string.Empty;
                if (FreshProtectedFollowWords.Contains(nextLower))
                {
                    kept.Add(raw);
                }
                continue;
            }

            if (lower is "clove" or "cloves" && hasGarlicOrShallot)
            {
                continue;
            }

            if (lower is "leaf" or "leaves" && !hasBay && i > 0)
            {
                continue;
            }

            if (lower is "sprig" or "sprigs" && i > 0)
            {
                continue;
            }

            if (lower is "stalk" or "stalks" or "rib" or "ribs" && hasCelery)
            {
                continue;
            }

            kept.Add(raw);
        }

        if (kept.Count == 0)
        {
            kept.AddRange(tokens);
        }

        if (kept.Count > 0)
        {
            var last = kept[^1];
            var singLast = SingularizeFoodWord(last);
            if (!string.Equals(last.ToLowerInvariant(), singLast, StringComparison.Ordinal))
            {
                kept[^1] =
                    char.IsUpper(last[0]) && singLast.Length > 0 && char.IsLower(singLast[0])
                        ? char.ToUpperInvariant(singLast[0]) + singLast[1..]
                        : singLast;
            }
        }

        return NormalizeCanonicalFoodName(string.Join(' ', kept).Trim());
    }

    private static string? MergeModifiersWithPreparationNote(
        IReadOnlyList<string> modifiers,
        string? existingPrepNote
    )
    {
        var cleanExisting = RecipeUnitAndSectionHelpers.CleanPreparationNote(existingPrepNote, 200);
        if (modifiers.Count == 0)
        {
            return cleanExisting;
        }

        var partsToPrepend = new List<string>();
        var existingLower = cleanExisting?.ToLowerInvariant() ?? string.Empty;

        foreach (var rawMod in modifiers)
        {
            var mod = rawMod.Trim();
            if (string.IsNullOrWhiteSpace(mod))
            {
                continue;
            }

            var modLower = mod.ToLowerInvariant();
            if (partsToPrepend.Any(p => string.Equals(p, mod, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (
                !string.IsNullOrEmpty(existingLower)
                && Regex.IsMatch(
                    existingLower,
                    $@"(?:^|\b){Regex.Escape(modLower)}(?:\b|$)",
                    RegexOptions.CultureInvariant
                )
            )
            {
                continue;
            }

            partsToPrepend.Add(mod);
        }

        if (partsToPrepend.Count == 0)
        {
            return cleanExisting;
        }

        var joinedNew = string.Join(", ", partsToPrepend);
        var combined = string.IsNullOrWhiteSpace(cleanExisting)
            ? joinedNew
            : $"{joinedNew}, {cleanExisting}";

        return RecipeUnitAndSectionHelpers.CleanPreparationNote(combined, 200);
    }
}
