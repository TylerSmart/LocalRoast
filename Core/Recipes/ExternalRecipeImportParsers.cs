using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Exceptions;

namespace App.Core.Recipes;

public static partial class ExternalRecipeImportParsers
{
    public const int MaxRecipesPerImport = 500;
    public const long MaxEntryBytes = 5 * 1024 * 1024; // 5 MB uncompressed per entry

    [GeneratedRegex(
        @"^(?:(?<whole>\d+)\s+(?<num>\d+)\s*/\s*(?<den>\d+)|(?<num>\d+)\s*/\s*(?<den>\d+)|(?<dec>\d+(?:\.\d+)?))(?:\s*(?:-|to|–)\s*(?:(?<whole2>\d+)\s+(?<num2>\d+)\s*/\s*(?<den2>\d+)|(?<num2>\d+)\s*/\s*(?<den2>\d+)|(?<dec2>\d+(?:\.\d+)?)))?\s*(?<rest>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex LeadingQtyRegex();

    [GeneratedRegex(
        @"^P(?:(?<days>\d+)D)?(?:T(?:(?<hours>\d+(?:\.\d+)?)H)?(?:(?<minutes>\d+(?:\.\d+)?)M)?(?:(?<seconds>\d+(?:\.\d+)?)S)?)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex IsoDurationRegex();

    [GeneratedRegex(
        @"(?<num>\d+(?:\.\d+)?)\s*(?<unit>h|hr|hrs|hour|hours|m|min|mins|minute|minutes)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex HumanDurationRegex();

    [GeneratedRegex(@"\d+(?:\.\d+)?", RegexOptions.CultureInvariant)]
    private static partial Regex FirstNumberRegex();

    private static readonly Dictionary<string, MeasurementUnit> UnitAliases = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["tsp"] = MeasurementUnit.Tsp,
        ["tsp."] = MeasurementUnit.Tsp,
        ["teaspoon"] = MeasurementUnit.Tsp,
        ["teaspoons"] = MeasurementUnit.Tsp,
        ["tbsp"] = MeasurementUnit.Tbsp,
        ["tbsp."] = MeasurementUnit.Tbsp,
        ["tbs"] = MeasurementUnit.Tbsp,
        ["tablespoon"] = MeasurementUnit.Tbsp,
        ["tablespoons"] = MeasurementUnit.Tbsp,
        ["cup"] = MeasurementUnit.Cup,
        ["cups"] = MeasurementUnit.Cup,
        ["c"] = MeasurementUnit.Cup,
        ["c."] = MeasurementUnit.Cup,
        ["oz"] = MeasurementUnit.Oz,
        ["oz."] = MeasurementUnit.Oz,
        ["ounce"] = MeasurementUnit.Oz,
        ["ounces"] = MeasurementUnit.Oz,
        ["fl oz"] = MeasurementUnit.FlOz,
        ["fl. oz."] = MeasurementUnit.FlOz,
        ["lb"] = MeasurementUnit.Lb,
        ["lb."] = MeasurementUnit.Lb,
        ["lbs"] = MeasurementUnit.Lb,
        ["lbs."] = MeasurementUnit.Lb,
        ["pound"] = MeasurementUnit.Lb,
        ["pounds"] = MeasurementUnit.Lb,
        ["g"] = MeasurementUnit.G,
        ["g."] = MeasurementUnit.G,
        ["gram"] = MeasurementUnit.G,
        ["grams"] = MeasurementUnit.G,
        ["kg"] = MeasurementUnit.Kg,
        ["kilogram"] = MeasurementUnit.Kg,
        ["kilograms"] = MeasurementUnit.Kg,
        ["ml"] = MeasurementUnit.Ml,
        ["milliliter"] = MeasurementUnit.Ml,
        ["milliliters"] = MeasurementUnit.Ml,
        ["l"] = MeasurementUnit.L,
        ["liter"] = MeasurementUnit.L,
        ["liters"] = MeasurementUnit.L,
        ["pt"] = MeasurementUnit.Pt,
        ["pint"] = MeasurementUnit.Pt,
        ["pints"] = MeasurementUnit.Pt,
        ["qt"] = MeasurementUnit.Qt,
        ["quart"] = MeasurementUnit.Qt,
        ["quarts"] = MeasurementUnit.Qt,
        ["gal"] = MeasurementUnit.Gal,
        ["gallon"] = MeasurementUnit.Gal,
        ["gallons"] = MeasurementUnit.Gal,
        ["pinch"] = MeasurementUnit.Pinch,
        ["pinches"] = MeasurementUnit.Pinch,
        ["dash"] = MeasurementUnit.Dash,
        ["dashes"] = MeasurementUnit.Dash,
        ["clove"] = MeasurementUnit.Clove,
        ["cloves"] = MeasurementUnit.Clove,
        ["can"] = MeasurementUnit.Can,
        ["cans"] = MeasurementUnit.Can,
        ["bunch"] = MeasurementUnit.Bunch,
        ["bunches"] = MeasurementUnit.Bunch,
        ["slice"] = MeasurementUnit.Slice,
        ["slices"] = MeasurementUnit.Slice,
        ["whole"] = MeasurementUnit.Whole,
    };

    private static readonly Dictionary<char, string> UnicodeFractions = new()
    {
        ['¼'] = "1/4",
        ['½'] = "1/2",
        ['¾'] = "3/4",
        ['⅓'] = "1/3",
        ['⅔'] = "2/3",
        ['⅛'] = "1/8",
        ['⅜'] = "3/8",
        ['⅝'] = "5/8",
        ['⅞'] = "7/8",
    };

    public static (
        ExternalRecipeImportFormat DetectedFormat,
        IReadOnlyList<ParsedExternalRecipe> Recipes,
        IReadOnlyList<string> Warnings
    ) Parse(
        Stream stream,
        string fileName,
        ExternalRecipeImportFormat requestedFormat = ExternalRecipeImportFormat.Auto
    )
    {
        if (stream is null)
        {
            throw new DomainValidationException("A recipe import file is required.");
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        if (buffer.Length == 0)
        {
            throw new DomainValidationException("The uploaded recipe import file is empty.");
        }

        var bytes = buffer.ToArray();
        var lowerName = (fileName ?? string.Empty).ToLowerInvariant();
        var warnings = new List<string>();
        var recipes = new List<ParsedExternalRecipe>();

        // Case 1: Single gzipped .paprikarecipe file (gzip magic bytes 1F 8B)
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            var jsonBytes = DecompressGzipBounded(bytes);
            var parsed = ParsePaprikaJsonElement(
                ParseJsonDocument(jsonBytes).RootElement,
                warnings
            );
            if (parsed is not null)
            {
                recipes.Add(parsed);
            }
            return (ExternalRecipeImportFormat.Paprika, recipes, warnings);
        }

        // Case 2: ZIP archive (.paprikarecipes or .zip export from Mealie/Tandoor)
        if (
            (bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B)
            || lowerName.EndsWith(".paprikarecipes", StringComparison.Ordinal)
            || lowerName.EndsWith(".zip", StringComparison.Ordinal)
        )
        {
            var detected = requestedFormat;
            using var zipStream = new MemoryStream(bytes);
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: false);

            foreach (var entry in archive.Entries)
            {
                if (recipes.Count >= MaxRecipesPerImport)
                {
                    warnings.Add(
                        $"Reached import limit of {MaxRecipesPerImport} recipes; remaining entries skipped."
                    );
                    break;
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    continue;
                }

                var entryLower = entry.Name.ToLowerInvariant();
                if (
                    !entryLower.EndsWith(".paprikarecipe", StringComparison.Ordinal)
                    && !entryLower.EndsWith(".json", StringComparison.Ordinal)
                )
                {
                    continue;
                }

                var entryBytes = ReadZipEntryBounded(entry);
                if (entryBytes.Length == 0)
                {
                    continue;
                }

                if (entryBytes.Length >= 2 && entryBytes[0] == 0x1F && entryBytes[1] == 0x8B)
                {
                    entryBytes = DecompressGzipBounded(entryBytes);
                }

                try
                {
                    using var doc = ParseJsonDocument(entryBytes);
                    var entryFormat =
                        requestedFormat == ExternalRecipeImportFormat.Auto
                            ? DetectJsonFormat(doc.RootElement, entryLower)
                            : requestedFormat;

                    if (detected == ExternalRecipeImportFormat.Auto)
                    {
                        detected = entryFormat;
                    }

                    ParseRootIntoList(doc.RootElement, entryFormat, recipes, warnings);
                }
                catch (Exception ex) when (ex is JsonException or DomainValidationException)
                {
                    warnings.Add($"Skipped '{entry.Name}': {ex.Message}");
                }
            }

            if (recipes.Count == 0)
            {
                throw new DomainValidationException(
                    "No valid Paprika, Mealie, or Tandoor recipes were found in the uploaded archive."
                );
            }

            return (
                detected == ExternalRecipeImportFormat.Auto
                    ? ExternalRecipeImportFormat.Paprika
                    : detected,
                recipes,
                warnings
            );
        }

        // Case 3: Plain JSON (.json / .paprikarecipe plain)
        using var jsonDoc = ParseJsonDocument(bytes);
        var resolvedFormat =
            requestedFormat == ExternalRecipeImportFormat.Auto
                ? DetectJsonFormat(jsonDoc.RootElement, lowerName)
                : requestedFormat;

        ParseRootIntoList(jsonDoc.RootElement, resolvedFormat, recipes, warnings);

        if (recipes.Count == 0)
        {
            throw new DomainValidationException(
                "No valid recipes could be parsed from the uploaded JSON file."
            );
        }

        return (resolvedFormat, recipes, warnings);
    }

    public static ExternalRecipeImportFormat DetectJsonFormat(
        JsonElement root,
        string fileNameHint = ""
    )
    {
        var sample =
            root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0 ? root[0] : root;

        if (fileNameHint.EndsWith(".paprikarecipe", StringComparison.OrdinalIgnoreCase))
        {
            return ExternalRecipeImportFormat.Paprika;
        }

        if (sample.ValueKind == JsonValueKind.Object)
        {
            if (
                sample.TryGetProperty("recipeIngredient", out _)
                || sample.TryGetProperty("recipeInstructions", out _)
                || sample.TryGetProperty("prepTime", out _)
                    && sample.TryGetProperty("performTime", out _)
            )
            {
                return ExternalRecipeImportFormat.Mealie;
            }

            if (
                sample.TryGetProperty("working_time", out _)
                || sample.TryGetProperty("waiting_time", out _)
                || (
                    sample.TryGetProperty("steps", out var stepsEl)
                    && stepsEl.ValueKind == JsonValueKind.Array
                )
            )
            {
                return ExternalRecipeImportFormat.Tandoor;
            }

            if (
                sample.TryGetProperty("ingredients", out var ingsEl)
                    && ingsEl.ValueKind == JsonValueKind.String
                || sample.TryGetProperty("directions", out _)
                || sample.TryGetProperty("photo_data", out _)
            )
            {
                return ExternalRecipeImportFormat.Paprika;
            }
        }

        return ExternalRecipeImportFormat.Paprika;
    }

    private static void ParseRootIntoList(
        JsonElement root,
        ExternalRecipeImportFormat format,
        List<ParsedExternalRecipe> recipes,
        List<string> warnings
    )
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                if (recipes.Count >= MaxRecipesPerImport)
                {
                    warnings.Add($"Reached import limit of {MaxRecipesPerImport} recipes.");
                    break;
                }

                var parsed = ParseSingleObject(item, format, warnings);
                if (parsed is not null)
                {
                    recipes.Add(parsed);
                }
            }
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            var parsed = ParseSingleObject(root, format, warnings);
            if (parsed is not null)
            {
                recipes.Add(parsed);
            }
        }
    }

    private static ParsedExternalRecipe? ParseSingleObject(
        JsonElement obj,
        ExternalRecipeImportFormat format,
        List<string> warnings
    )
    {
        return format switch
        {
            ExternalRecipeImportFormat.Mealie => ParseMealieJsonElement(obj),
            ExternalRecipeImportFormat.Tandoor => ParseTandoorJsonElement(obj),
            _ => ParsePaprikaJsonElement(obj, warnings),
        };
    }

    private static ParsedExternalRecipe? ParsePaprikaJsonElement(
        JsonElement obj,
        List<string> warnings
    )
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var title = GetString(obj, "name") ?? GetString(obj, "title");
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var ingredientsText = GetString(obj, "ingredients") ?? string.Empty;
        var ingredients = ParseMultilineIngredients(ingredientsText);

        var directionsText = GetString(obj, "directions") ?? string.Empty;
        var steps = SplitParagraphSteps(directionsText);

        var categories = GetStringArray(obj, "categories");
        var servingsRaw = GetString(obj, "servings");
        var baseServings = ExtractServings(servingsRaw);

        byte[]? photoBytes = null;
        string? photoName = null;
        var photoData = GetString(obj, "photo_data");
        if (!string.IsNullOrWhiteSpace(photoData))
        {
            try
            {
                var decoded = Convert.FromBase64String(photoData.Trim());
                if (decoded.Length > 0 && decoded.Length <= MaxEntryBytes)
                {
                    photoBytes = decoded;
                    photoName = GetString(obj, "photo") ?? "cover.jpg";
                }
            }
            catch (FormatException)
            {
                warnings.Add($"Ignored invalid base64 photo on '{title}'.");
            }
        }

        var prepMinutes = ParseFlexibleDurationMinutes(GetString(obj, "prep_time"));
        var cookMinutes = ParseFlexibleDurationMinutes(GetString(obj, "cook_time"));
        var totalMinutes =
            ParseFlexibleDurationMinutes(GetString(obj, "total_time"))
            ?? (
                prepMinutes.HasValue || cookMinutes.HasValue
                    ? (prepMinutes ?? 0) + (cookMinutes ?? 0)
                    : null
            );

        var description = CombineNotes(GetString(obj, "description"), GetString(obj, "notes"));

        return new ParsedExternalRecipe(
            Title: Truncate(title.Trim(), 200)!,
            Description: description,
            BaseServings: baseServings,
            YieldDisplay: Truncate(servingsRaw, 100),
            PrepTimeMinutes: prepMinutes,
            CookTimeMinutes: cookMinutes,
            TotalTimeMinutes: totalMinutes,
            SourceName: Truncate(GetString(obj, "source"), 200),
            SourceUrl: Truncate(GetString(obj, "source_url"), 2048),
            TagNames: categories,
            Ingredients: ingredients,
            Steps: steps,
            PhotoBytes: photoBytes,
            PhotoFileName: photoName
        );
    }

    private static ParsedExternalRecipe? ParseMealieJsonElement(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var title = GetString(obj, "name") ?? GetString(obj, "title");
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var ingredients = new List<ParsedExternalIngredient>();
        if (
            obj.TryGetProperty("recipeIngredient", out var ingArray)
            && ingArray.ValueKind == JsonValueKind.Array
        )
        {
            foreach (var item in ingArray.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var line = item.GetString();
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        ingredients.Add(ParseIngredientLine(line, null));
                    }
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    var section = GetString(item, "title");
                    var note =
                        GetString(item, "note")
                        ?? GetString(item, "display")
                        ?? GetString(item, "originalText");
                    var foodName = GetNestedString(item, "food", "name");
                    var qty = GetNullableDecimal(item, "quantity");
                    var unitName = GetNestedString(item, "unit", "name");

                    if (qty.HasValue && !string.IsNullOrWhiteSpace(foodName))
                    {
                        var (unit, customUnit) = ResolveUnit(unitName);
                        ingredients.Add(
                            new ParsedExternalIngredient(
                                DisplayName: Truncate(foodName.Trim(), 200)!,
                                Quantity: qty > 0 ? qty : null,
                                Unit: unit,
                                CustomUnitName: customUnit,
                                PreparationNote: Truncate(note, 200),
                                SectionName: Truncate(section, 150),
                                OriginalRawText: Truncate(note, 500)
                            )
                        );
                    }
                    else if (!string.IsNullOrWhiteSpace(note))
                    {
                        ingredients.Add(ParseIngredientLine(note, section));
                    }
                }
            }
        }

        var steps = new List<string>();
        if (
            obj.TryGetProperty("recipeInstructions", out var stepsArray)
            && stepsArray.ValueKind == JsonValueKind.Array
        )
        {
            foreach (var item in stepsArray.EnumerateArray())
            {
                var text =
                    item.ValueKind == JsonValueKind.String
                        ? item.GetString()
                        : GetString(item, "text");
                if (!string.IsNullOrWhiteSpace(text))
                {
                    steps.Add(Truncate(text.Trim(), 4000)!);
                }
            }
        }

        var tagNames = new List<string>();
        foreach (var propName in new[] { "tags", "recipeCategory" })
        {
            if (obj.TryGetProperty(propName, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    var name =
                        el.ValueKind == JsonValueKind.String
                            ? el.GetString()
                            : GetString(el, "name");
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        tagNames.Add(name.Trim());
                    }
                }
            }
        }

        var prepMinutes = ParseFlexibleDurationMinutes(GetString(obj, "prepTime"));
        var cookMinutes =
            ParseFlexibleDurationMinutes(GetString(obj, "performTime"))
            ?? ParseFlexibleDurationMinutes(GetString(obj, "cookTime"));
        var totalMinutes =
            ParseFlexibleDurationMinutes(GetString(obj, "totalTime"))
            ?? (
                prepMinutes.HasValue || cookMinutes.HasValue
                    ? (prepMinutes ?? 0) + (cookMinutes ?? 0)
                    : null
            );

        var yieldRaw = GetString(obj, "recipeYield");
        var recipeServings = GetNullableDecimal(obj, "recipeServings");
        var baseServings = recipeServings is > 0 and <= 999
            ? recipeServings.Value
            : ExtractServings(yieldRaw);

        return new ParsedExternalRecipe(
            Title: Truncate(title.Trim(), 200)!,
            Description: Truncate(GetString(obj, "description"), 4000),
            BaseServings: baseServings,
            YieldDisplay: Truncate(yieldRaw, 100),
            PrepTimeMinutes: prepMinutes,
            CookTimeMinutes: cookMinutes,
            TotalTimeMinutes: totalMinutes,
            SourceName: "Mealie",
            SourceUrl: Truncate(GetString(obj, "orgURL") ?? GetString(obj, "url"), 2048),
            TagNames: tagNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Ingredients: ingredients,
            Steps: steps
        );
    }

    private static ParsedExternalRecipe? ParseTandoorJsonElement(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var title = GetString(obj, "name") ?? GetString(obj, "title");
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var ingredients = new List<ParsedExternalIngredient>();
        var steps = new List<string>();

        if (
            obj.TryGetProperty("steps", out var stepsArr)
            && stepsArr.ValueKind == JsonValueKind.Array
        )
        {
            foreach (var step in stepsArr.EnumerateArray())
            {
                if (step.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var stepName = GetString(step, "name");
                var instruction = GetString(step, "instruction");
                if (!string.IsNullOrWhiteSpace(instruction))
                {
                    steps.Add(Truncate(instruction.Trim(), 4000)!);
                }

                if (
                    step.TryGetProperty("ingredients", out var ingsArr)
                    && ingsArr.ValueKind == JsonValueKind.Array
                )
                {
                    foreach (var ing in ingsArr.EnumerateArray())
                    {
                        var foodName = GetNestedString(ing, "food", "name");
                        if (string.IsNullOrWhiteSpace(foodName))
                        {
                            continue;
                        }

                        var amount = GetNullableDecimal(ing, "amount");
                        var unitName = GetNestedString(ing, "unit", "name");
                        var note = GetString(ing, "note");
                        var (unit, customUnit) = ResolveUnit(unitName);

                        ingredients.Add(
                            new ParsedExternalIngredient(
                                DisplayName: Truncate(foodName.Trim(), 200)!,
                                Quantity: amount > 0 ? amount : null,
                                Unit: unit,
                                CustomUnitName: customUnit,
                                PreparationNote: Truncate(note, 200),
                                SectionName: Truncate(stepName, 150)
                            )
                        );
                    }
                }
            }
        }

        var keywords = new List<string>();
        if (obj.TryGetProperty("keywords", out var kwArr) && kwArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var kw in kwArr.EnumerateArray())
            {
                var name =
                    kw.ValueKind == JsonValueKind.String ? kw.GetString() : GetString(kw, "name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    keywords.Add(name.Trim());
                }
            }
        }

        var workingTime = GetNullableInt(obj, "working_time");
        var waitingTime = GetNullableInt(obj, "waiting_time");
        var totalTime =
            workingTime.HasValue || waitingTime.HasValue
                ? (workingTime ?? 0) + (waitingTime ?? 0)
                : (int?)null;

        var servingsVal = GetNullableDecimal(obj, "servings");
        var servingsText = GetString(obj, "servings_text");
        var baseServings = servingsVal is > 0 and <= 999
            ? servingsVal.Value
            : ExtractServings(servingsText);

        return new ParsedExternalRecipe(
            Title: Truncate(title.Trim(), 200)!,
            Description: Truncate(GetString(obj, "description"), 4000),
            BaseServings: baseServings,
            YieldDisplay: Truncate(servingsText, 100),
            PrepTimeMinutes: workingTime,
            CookTimeMinutes: waitingTime,
            TotalTimeMinutes: totalTime,
            ActiveTimeMinutes: workingTime,
            PassiveTimeMinutes: waitingTime,
            SourceName: "Tandoor",
            SourceUrl: Truncate(GetString(obj, "source_url"), 2048),
            TagNames: keywords.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Ingredients: ingredients,
            Steps: steps
        );
    }

    public static IReadOnlyList<ParsedExternalIngredient> ParseMultilineIngredients(string raw)
    {
        var result = new List<ParsedExternalIngredient>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return result;
        }

        string? currentSection = null;
        foreach (var rawLine in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.EndsWith(':') && line.Length <= 80 && !char.IsDigit(line[0]))
            {
                currentSection = line.TrimEnd(':').Trim();
                continue;
            }

            line = line.TrimStart('-', '*', '•', ' ').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            result.Add(ParseIngredientLine(line, currentSection));
        }

        return result;
    }

    public static ParsedExternalIngredient ParseIngredientLine(string rawLine, string? sectionName)
    {
        var expanded = ExpandUnicodeFractions(rawLine.Trim());
        var match = LeadingQtyRegex().Match(expanded);

        decimal? qty = null;
        decimal? maxQty = null;
        var rest = expanded;

        if (match.Success)
        {
            qty = ParseMatchedNumber(match, "whole", "num", "den", "dec");
            maxQty = ParseMatchedNumber(match, "whole2", "num2", "den2", "dec2");
            rest = match.Groups["rest"].Value.Trim();
        }

        MeasurementUnit? unit = null;
        string? customUnit = null;

        if (qty.HasValue && rest.Length > 0)
        {
            var parts = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1 && UnitAliases.TryGetValue(parts[0], out var parsedUnit))
            {
                unit = parsedUnit;
                rest = parts.Length > 1 ? parts[1].Trim() : string.Empty;
            }
        }

        string? prepNote = null;
        var commaIdx = rest.IndexOf(',');
        if (commaIdx > 0 && commaIdx < rest.Length - 1)
        {
            prepNote = rest[(commaIdx + 1)..].Trim();
            rest = rest[..commaIdx].Trim();
        }

        var displayName = string.IsNullOrWhiteSpace(rest) ? rawLine.Trim() : rest;
        if (string.Equals(displayName, "of", StringComparison.OrdinalIgnoreCase))
        {
            displayName = rawLine.Trim();
        }
        else if (displayName.StartsWith("of ", StringComparison.OrdinalIgnoreCase))
        {
            displayName = displayName[3..].Trim();
        }

        return new ParsedExternalIngredient(
            DisplayName: Truncate(displayName, 200)!,
            Quantity: qty is > 0 ? qty : null,
            MaxQuantity: maxQty is > 0 ? maxQty : null,
            Unit: unit,
            CustomUnitName: customUnit,
            PreparationNote: Truncate(prepNote, 200),
            SectionName: Truncate(sectionName, 150),
            OriginalRawText: Truncate(rawLine.Trim(), 500)
        );
    }

    public static int? ParseFlexibleDurationMinutes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        var iso = IsoDurationRegex().Match(trimmed);
        if (
            iso.Success
            && (
                iso.Groups["days"].Success
                || iso.Groups["hours"].Success
                || iso.Groups["minutes"].Success
                || iso.Groups["seconds"].Success
            )
        )
        {
            var total = 0d;
            if (
                double.TryParse(
                    iso.Groups["days"].Value,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var d
                )
            )
                total += d * 1440d;
            if (
                double.TryParse(
                    iso.Groups["hours"].Value,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var h
                )
            )
                total += h * 60d;
            if (
                double.TryParse(
                    iso.Groups["minutes"].Value,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var m
                )
            )
                total += m;
            if (
                double.TryParse(
                    iso.Groups["seconds"].Value,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var s
                )
            )
                total += s / 60d;

            var rounded = (int)Math.Round(total);
            return rounded > 0 ? Math.Clamp(rounded, 1, 10080) : null;
        }

        var humanMatches = HumanDurationRegex().Matches(trimmed);
        if (humanMatches.Count > 0)
        {
            var total = 0d;
            foreach (Match hm in humanMatches)
            {
                if (
                    !double.TryParse(
                        hm.Groups["num"].Value,
                        NumberStyles.Any,
                        CultureInfo.InvariantCulture,
                        out var val
                    )
                )
                    continue;
                var unit = hm.Groups["unit"].Value.ToLowerInvariant();
                total += unit.StartsWith('h') ? val * 60d : val;
            }
            var rounded = (int)Math.Round(total);
            return rounded > 0 ? Math.Clamp(rounded, 1, 10080) : null;
        }

        if (
            int.TryParse(
                trimmed,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var directInt
            )
            && directInt > 0
        )
        {
            return Math.Clamp(directInt, 1, 10080);
        }

        return null;
    }

    private static IReadOnlyList<string> SplitParagraphSteps(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw.Split(["\r\n\r\n", "\n\n", "\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Select(s => Truncate(s, 4000)!)
            .ToList();
    }

    private static decimal ExtractServings(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 4m;
        }

        var match = FirstNumberRegex().Match(raw);
        if (
            match.Success
            && decimal.TryParse(
                match.Value,
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out var val
            )
            && val >= 0.25m
            && val <= 999m
        )
        {
            return val;
        }

        return 4m;
    }

    private static (MeasurementUnit? Unit, string? CustomUnit) ResolveUnit(string? rawUnit)
    {
        if (string.IsNullOrWhiteSpace(rawUnit))
        {
            return (null, null);
        }

        var trimmed = rawUnit.Trim();
        if (UnitAliases.TryGetValue(trimmed, out var matched))
        {
            return (matched, null);
        }

        return (MeasurementUnit.Custom, Truncate(trimmed, 64));
    }

    private static decimal? ParseMatchedNumber(
        Match match,
        string wholeGroup,
        string numGroup,
        string denGroup,
        string decGroup
    )
    {
        if (match.Groups[decGroup].Success)
        {
            return decimal.TryParse(
                match.Groups[decGroup].Value,
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out var d
            )
                ? d
                : null;
        }

        if (match.Groups[numGroup].Success && match.Groups[denGroup].Success)
        {
            var whole =
                match.Groups[wholeGroup].Success
                && decimal.TryParse(
                    match.Groups[wholeGroup].Value,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var w
                )
                    ? w
                    : 0m;
            if (
                decimal.TryParse(
                    match.Groups[numGroup].Value,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var n
                )
                && decimal.TryParse(
                    match.Groups[denGroup].Value,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var den
                )
                && den != 0m
            )
            {
                return whole + Math.Round(n / den, 4);
            }
        }

        return null;
    }

    private static string ExpandUnicodeFractions(string input)
    {
        var chars = new List<char>(input.Length + 4);
        foreach (var ch in input)
        {
            if (UnicodeFractions.TryGetValue(ch, out var rep))
            {
                if (chars.Count > 0 && char.IsDigit(chars[^1]))
                {
                    chars.Add(' ');
                }
                chars.AddRange(rep);
            }
            else
            {
                chars.Add(ch);
            }
        }
        return new string(chars.ToArray());
    }

    private static byte[] DecompressGzipBounded(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        CopyBounded(gzip, output, MaxEntryBytes, "gzip entry");
        return output.ToArray();
    }

    private static byte[] ReadZipEntryBounded(ZipArchiveEntry entry)
    {
        using var entryStream = entry.Open();
        using var output = new MemoryStream();
        CopyBounded(entryStream, output, MaxEntryBytes, entry.Name);
        return output.ToArray();
    }

    private static void CopyBounded(Stream source, Stream destination, long maxBytes, string label)
    {
        var buffer = new byte[16384];
        long total = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new DomainValidationException(
                    $"Import entry '{label}' exceeds the {maxBytes / (1024 * 1024)} MB safety limit."
                );
            }
            destination.Write(buffer, 0, read);
        }
    }

    private static JsonDocument ParseJsonDocument(byte[] utf8Bytes)
    {
        try
        {
            return JsonDocument.Parse(utf8Bytes);
        }
        catch (JsonException ex)
        {
            throw new DomainValidationException($"Invalid recipe JSON: {ex.Message}");
        }
    }

    private static string? GetString(JsonElement obj, string prop)
    {
        if (obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String)
        {
            var val = el.GetString();
            return string.IsNullOrWhiteSpace(val) ? null : val;
        }
        return null;
    }

    private static string? GetNestedString(JsonElement obj, string parent, string child)
    {
        if (
            obj.TryGetProperty(parent, out var p)
            && p.ValueKind == JsonValueKind.Object
            && p.TryGetProperty(child, out var c)
            && c.ValueKind == JsonValueKind.String
        )
        {
            return c.GetString();
        }
        return null;
    }

    private static decimal? GetNullableDecimal(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el))
        {
            return null;
        }
        return el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var d) ? d : null;
    }

    private static int? GetNullableInt(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el))
        {
            return null;
        }
        return el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var i) ? i : null;
    }

    private static List<string> GetStringArray(JsonElement obj, string prop)
    {
        var list = new List<string>();
        if (obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var val = item.GetString();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        list.Add(val.Trim());
                    }
                }
            }
        }
        return list;
    }

    private static string? CombineNotes(string? desc, string? notes)
    {
        var d = string.IsNullOrWhiteSpace(desc) ? null : desc.Trim();
        var n = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (d is null && n is null)
            return null;
        if (d is null)
            return Truncate(n, 4000);
        if (n is null)
            return Truncate(d, 4000);
        return Truncate($"{d}\n\n{n}", 4000);
    }

    private static string? Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value))
            return value;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}
