using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace App.Core.Recipes;

public static partial class RecipeExportFormatter
{
    [GeneratedRegex(
        @"\|\|(?<json>\{.*?\})\|\|",
        RegexOptions.Singleline | RegexOptions.CultureInvariant
    )]
    private static partial Regex InlineTokenRegex();

    public static string FormatMarkdownCookbook(
        IReadOnlyList<RecipeDetailDto> recipes,
        string title = "LocalRoast Cookbook"
    )
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {title}");
        sb.AppendLine();
        sb.AppendLine(
            $"_Exported {recipes.Count} recipe(s) on {DateTimeOffset.UtcNow:yyyy-MM-dd}._"
        );
        sb.AppendLine();

        if (recipes.Count > 1)
        {
            sb.AppendLine("## Table of Contents");
            sb.AppendLine();
            foreach (var r in recipes)
            {
                sb.AppendLine($"- [{r.Title}](#{ToAnchorSlug(r.Title)})");
            }
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
        }

        foreach (var r in recipes)
        {
            sb.AppendLine($"## {r.Title}");
            sb.AppendLine();

            var metaParts = new List<string>
            {
                !string.IsNullOrWhiteSpace(r.YieldDisplay)
                    ? $"**Yield:** {r.YieldDisplay}"
                    : $"**Servings:** {r.BaseServings:0.##}",
            };
            if (r.TotalTimeMinutes.HasValue)
            {
                metaParts.Add($"**Total Time:** {r.TotalTimeMinutes.Value} min");
            }
            if (r.ActiveTimeMinutes.HasValue)
            {
                metaParts.Add($"**Active:** {r.ActiveTimeMinutes.Value} min");
            }
            if (r.Difficulty.HasValue)
            {
                metaParts.Add($"**Difficulty:** {r.Difficulty.Value}");
            }
            if (!string.IsNullOrWhiteSpace(r.SourceName))
            {
                metaParts.Add($"**Source:** {r.SourceName}");
            }
            sb.AppendLine(string.Join(" · ", metaParts));
            sb.AppendLine();

            if (!string.IsNullOrWhiteSpace(r.Description))
            {
                sb.AppendLine(r.Description.Trim());
                sb.AppendLine();
            }

            sb.AppendLine("### Ingredients");
            sb.AppendLine();
            string? currentSection = null;
            foreach (var ing in r.Ingredients.OrderBy(i => i.SortOrder))
            {
                if (
                    !string.IsNullOrWhiteSpace(ing.SectionName)
                    && !string.Equals(
                        ing.SectionName,
                        currentSection,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    currentSection = ing.SectionName;
                    sb.AppendLine();
                    sb.AppendLine($"**{currentSection}**");
                }

                sb.AppendLine($"- {FormatIngredientLine(ing)}");
            }
            sb.AppendLine();

            sb.AppendLine("### Instructions");
            sb.AppendLine();
            string? currentStepSection = null;
            foreach (var step in r.Steps.OrderBy(s => s.StepNumber))
            {
                if (
                    !string.IsNullOrWhiteSpace(step.SectionName)
                    && !string.Equals(
                        step.SectionName,
                        currentStepSection,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    currentStepSection = step.SectionName;
                    sb.AppendLine();
                    sb.AppendLine($"**{currentStepSection}**");
                }

                sb.AppendLine($"{step.StepNumber}. {HumanizeStepTokens(step.Instruction)}");
            }
            sb.AppendLine();

            if (!string.IsNullOrWhiteSpace(r.StorageReheatNotes))
            {
                sb.AppendLine("### Storage & Reheating");
                sb.AppendLine();
                sb.AppendLine(r.StorageReheatNotes.Trim());
                sb.AppendLine();
            }

            var latestNote = r.CookLogs?.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Notes));
            if (latestNote is not null)
            {
                sb.AppendLine(
                    $"> **Cook Note ({latestNote.CookedAt:yyyy-MM-dd}):** {latestNote.Notes!.Trim()}"
                );
                sb.AppendLine();
            }

            sb.AppendLine("---");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    public static string FormatPrintableCookbookHtml(
        IReadOnlyList<RecipeDetailDto> recipes,
        string title = "LocalRoast Cookbook"
    )
    {
        var sb = new StringBuilder();
        var encTitle = WebUtility.HtmlEncode(title);
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"/>");
        sb.AppendLine($"<title>{encTitle}</title>");
        sb.AppendLine(
            """
            <style>
              body { font-family: Georgia, "Times New Roman", serif; color: #1c1917; max-width: 760px; margin: 0 auto; padding: 24px; line-height: 1.5; }
              .cover { border-bottom: 2px solid #44403c; padding-bottom: 16px; margin-bottom: 28px; }
              .cover h1 { margin: 0 0 6px; font-size: 2rem; }
              .toc ul { columns: 2; padding-left: 18px; }
              .recipe-page { margin-bottom: 40px; padding-bottom: 24px; border-bottom: 1px solid #d6d3d1; }
              .recipe-page h2 { margin: 0 0 6px; font-size: 1.5rem; }
              .meta { font-family: system-ui, sans-serif; font-size: 0.85rem; color: #57534e; margin-bottom: 12px; }
              .desc { font-style: italic; margin: 0 0 14px; }
              .cols { display: grid; grid-template-columns: 240px 1fr; gap: 24px; }
              .section-lbl { font-family: system-ui, sans-serif; font-size: 0.78rem; text-transform: uppercase; letter-spacing: 0.05em; font-weight: 700; margin: 10px 0 4px; color: #44403c; }
              ul.ings, ol.steps { margin: 0; padding-left: 18px; }
              ul.ings li, ol.steps li { margin-bottom: 5px; }
              .note-box { margin-top: 14px; padding: 10px 12px; background: #f5f5f4; border-left: 3px solid #78716c; font-size: 0.9rem; }
              @media print {
                body { padding: 0; max-width: none; }
                .recipe-page { page-break-after: always; border-bottom: none; margin-bottom: 0; }
                .recipe-page:last-of-type { page-break-after: auto; }
              }
              @media (max-width: 640px) { .cols { grid-template-columns: 1fr; } .toc ul { columns: 1; } }
            </style>
            </head><body>
            """
        );

        sb.AppendLine($"<header class=\"cover\"><h1>{encTitle}</h1>");
        sb.AppendLine(
            $"<p class=\"meta\">{recipes.Count} recipe(s) · Generated {DateTimeOffset.UtcNow:MMMM d, yyyy}</p></header>"
        );

        if (recipes.Count > 1)
        {
            sb.AppendLine("<nav class=\"toc\"><h2>Contents</h2><ul>");
            foreach (var r in recipes)
            {
                sb.AppendLine(
                    $"<li><a href=\"#{ToAnchorSlug(r.Title)}\">{WebUtility.HtmlEncode(r.Title)}</a></li>"
                );
            }
            sb.AppendLine("</ul></nav>");
        }

        foreach (var r in recipes)
        {
            sb.AppendLine($"<article class=\"recipe-page\" id=\"{ToAnchorSlug(r.Title)}\">");
            sb.AppendLine($"<h2>{WebUtility.HtmlEncode(r.Title)}</h2>");

            var meta = new List<string>
            {
                !string.IsNullOrWhiteSpace(r.YieldDisplay)
                    ? WebUtility.HtmlEncode(r.YieldDisplay)
                    : $"{r.BaseServings:0.##} servings",
            };
            if (r.TotalTimeMinutes.HasValue)
            {
                meta.Add($"{r.TotalTimeMinutes.Value} min total");
            }
            if (r.Difficulty.HasValue)
            {
                meta.Add(r.Difficulty.Value.ToString());
            }
            if (!string.IsNullOrWhiteSpace(r.SourceName))
            {
                meta.Add(WebUtility.HtmlEncode(r.SourceName));
            }
            sb.AppendLine($"<div class=\"meta\">{string.Join(" · ", meta)}</div>");

            if (!string.IsNullOrWhiteSpace(r.Description))
            {
                sb.AppendLine(
                    $"<p class=\"desc\">{WebUtility.HtmlEncode(r.Description.Trim())}</p>"
                );
            }

            sb.AppendLine("<div class=\"cols\"><section><h3>Ingredients</h3><ul class=\"ings\">");
            foreach (var ing in r.Ingredients.OrderBy(i => i.SortOrder))
            {
                sb.AppendLine($"<li>{WebUtility.HtmlEncode(FormatIngredientLine(ing))}</li>");
            }
            sb.AppendLine("</ul></section><section><h3>Instructions</h3><ol class=\"steps\">");
            foreach (var step in r.Steps.OrderBy(s => s.StepNumber))
            {
                sb.AppendLine(
                    $"<li>{WebUtility.HtmlEncode(HumanizeStepTokens(step.Instruction))}</li>"
                );
            }
            sb.AppendLine("</ol></section></div>");

            if (!string.IsNullOrWhiteSpace(r.StorageReheatNotes))
            {
                sb.AppendLine(
                    $"<div class=\"note-box\"><strong>Storage &amp; Reheating:</strong> {WebUtility.HtmlEncode(r.StorageReheatNotes.Trim())}</div>"
                );
            }

            sb.AppendLine("</article>");
        }

        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    public static string HumanizeStepTokens(string? instruction)
    {
        if (string.IsNullOrWhiteSpace(instruction))
        {
            return string.Empty;
        }

        return InlineTokenRegex()
            .Replace(
                instruction,
                match =>
                {
                    var rawJson = match.Groups["json"].Value;
                    try
                    {
                        using var doc = JsonDocument.Parse(rawJson);
                        var root = doc.RootElement;
                        var type =
                            root.TryGetProperty("type", out var tEl)
                            && tEl.ValueKind == JsonValueKind.String
                                ? tEl.GetString()
                                : null;

                        if (string.Equals(type, "timer", StringComparison.OrdinalIgnoreCase))
                        {
                            var secs =
                                root.TryGetProperty("seconds", out var sEl)
                                && sEl.TryGetInt32(out var s)
                                    ? s
                                    : 0;
                            var label =
                                root.TryGetProperty("label", out var lEl)
                                && lEl.ValueKind == JsonValueKind.String
                                    ? lEl.GetString()
                                    : null;
                            var durText =
                                secs >= 3600 ? $"{secs / 3600d:0.#}h"
                                : secs >= 60 ? $"{Math.Round(secs / 60d)}m"
                                : $"{secs}s";
                            return string.IsNullOrWhiteSpace(label)
                                ? durText
                                : $"{durText} ({label})";
                        }

                        if (string.Equals(type, "temperature", StringComparison.OrdinalIgnoreCase))
                        {
                            if (
                                root.TryGetProperty("fahrenheit", out var fEl)
                                && fEl.TryGetDouble(out var f)
                            )
                            {
                                return $"{f:0.#}°F";
                            }
                        }

                        if (string.Equals(type, "dimension", StringComparison.OrdinalIgnoreCase))
                        {
                            var val =
                                root.TryGetProperty("value", out var vEl)
                                && vEl.TryGetDouble(out var v)
                                    ? v.ToString("0.##")
                                    : "";
                            var unit =
                                root.TryGetProperty("unit", out var uEl)
                                && uEl.ValueKind == JsonValueKind.String
                                    ? uEl.GetString()
                                    : "";
                            return $"{val} {unit}".Trim();
                        }

                        // Inline ingredient amount token
                        var amount =
                            root.TryGetProperty("amount", out var aEl)
                            && aEl.TryGetDouble(out var a)
                                ? a.ToString("0.##")
                                : "";
                        var ingUnit =
                            root.TryGetProperty("unit", out var iuEl)
                            && iuEl.ValueKind == JsonValueKind.String
                                ? iuEl.GetString()
                                : "";
                        var ingName =
                            root.TryGetProperty("ingredient", out var inEl)
                            && inEl.ValueKind == JsonValueKind.String
                                ? inEl.GetString()
                                : "";
                        return string.Join(
                            " ",
                            new[] { amount, ingUnit, ingName }.Where(p =>
                                !string.IsNullOrWhiteSpace(p)
                            )
                        );
                    }
                    catch
                    {
                        return string.Empty;
                    }
                }
            )
            .Trim();
    }

    private static string FormatIngredientLine(RecipeIngredientDto ing)
    {
        var parts = new List<string>();
        if (ing.Quantity.HasValue)
        {
            parts.Add(
                ing.MaxQuantity.HasValue
                    ? $"{ing.Quantity.Value:0.##}–{ing.MaxQuantity.Value:0.##}"
                    : $"{ing.Quantity.Value:0.##}"
            );
        }
        if (ing.Unit == MeasurementUnit.Custom && !string.IsNullOrWhiteSpace(ing.CustomUnitName))
        {
            parts.Add(ing.CustomUnitName);
        }
        else if (ing.Unit.HasValue && ing.Unit != MeasurementUnit.Custom)
        {
            parts.Add(ing.Unit.Value.ToString().ToLowerInvariant());
        }
        parts.Add(ing.DisplayName);
        var line = string.Join(" ", parts);
        if (!string.IsNullOrWhiteSpace(ing.PreparationNote))
        {
            line += $", {ing.PreparationNote}";
        }
        if (ing.IsOptional)
        {
            line += " (optional)";
        }
        return line;
    }

    private static string ToAnchorSlug(string title)
    {
        var chars = title
            .ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        return new string(chars).Trim('-');
    }
}
