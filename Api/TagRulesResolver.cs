using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jellyfin.Plugin.ScrunchSync.Configuration;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Which tag rules the app gets for a person, as the JSON the app reads,
/// and the one-time conversion of the old two fixed
/// labels into rules.
/// </summary>
public static class TagRulesResolver
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>
    /// The rules that apply to a person: their own selection when they have
    /// one (it replaces the full set), otherwise every rule.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>The rules in the server's order.</returns>
    public static IReadOnlyList<TagRule> RulesFor(PluginConfiguration config, Guid userId)
    {
        var selection = config.UserTagRuleSelections.FirstOrDefault(s => s.UserId == userId);
        if (selection == null)
        {
            return config.TagRules;
        }

        var picked = new HashSet<string>(selection.RuleIds, StringComparer.Ordinal);
        return config.TagRules.Where(r => picked.Contains(r.Id)).ToList();
    }

    /// <summary>The rules for a person as the app's JSON array.</summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>A JSON array string; "[]" when there are none.</returns>
    public static string ToJson(PluginConfiguration config, Guid userId)
    {
        var rules = RulesFor(config, userId).Select(r => new
        {
            id = r.Id,
            name = r.Name,
            tags = r.Tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList(),
            explanation = r.Explanation,
            icon = r.Icon,
            color = r.Color,
            showBadge = r.ShowBadge,
            download = r.Download is "warn" or "block" ? r.Download : "allow",
            message = r.Message,
            offersReplacement = r.OffersReplacement,
        });
        return JsonSerializer.Serialize(rules, JsonOptions);
    }
}
