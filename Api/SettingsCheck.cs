using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.ScrunchSync.Configuration;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The checks a save from the settings page must pass: addresses are http or https, and the
/// intro and credits patterns are valid. Only the settings the save names are checked, so a
/// value saved before these checks existed doesn't block saving something else.
/// </summary>
internal static class SettingsCheck
{
    private static readonly (string Name, string Label)[] Addresses =
    {
        (nameof(PluginConfiguration.SeerrBaseUrl), "Seerr address"),
        (nameof(PluginConfiguration.ScrobBaseUrl), "Scrob address"),
        (nameof(PluginConfiguration.ForgejoBaseUrl), "Forgejo address"),
    };

    /// <summary>
    /// What's wrong with the settings a save names, if anything.
    /// </summary>
    /// <param name="next">The configuration after the save.</param>
    /// <param name="named">The setting names in the save.</param>
    /// <returns>One entry per problem; empty when the save may go ahead.</returns>
    public static List<SettingProblem> Problems(PluginConfiguration next, ISet<string> named)
    {
        var problems = new List<SettingProblem>();
        foreach (var (name, label) in Addresses.Where(a => named.Contains(a.Name)))
        {
            var value = (string)typeof(PluginConfiguration).GetProperty(name)!.GetValue(next)!;
            if (AddressProblem(value) is string why)
            {
                problems.Add(new SettingProblem { Setting = name, Message = $"{label}: {why}" });
            }
        }

        if (named.Contains(nameof(PluginConfiguration.IntroPattern)))
        {
            AddPattern(problems, nameof(PluginConfiguration.IntroPattern), "Intro pattern", next.IntroPattern);
        }

        if (named.Contains(nameof(PluginConfiguration.CreditsPattern)))
        {
            AddPattern(problems, nameof(PluginConfiguration.CreditsPattern), "Credits pattern", next.CreditsPattern);
        }

        if (named.Contains(nameof(PluginConfiguration.UserAutoSkipSettingsOverrides)))
        {
            foreach (var entry in next.UserAutoSkipSettingsOverrides)
            {
                var who = string.IsNullOrWhiteSpace(entry.UserName) ? "one person" : entry.UserName;
                AddPattern(problems, nameof(PluginConfiguration.UserAutoSkipSettingsOverrides), $"Intro pattern for {who}", entry.IntroPattern);
                AddPattern(problems, nameof(PluginConfiguration.UserAutoSkipSettingsOverrides), $"Credits pattern for {who}", entry.CreditsPattern);
            }
        }

        return problems;
    }

    /// <summary>
    /// Why an address can't be used, or null when it can (empty means not set).
    /// </summary>
    /// <param name="value">The address.</param>
    /// <returns>The reason, or null.</returns>
    internal static string? AddressProblem(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.Trim().Length != value.Length || value.Any(char.IsWhiteSpace))
        {
            return "take out the spaces.";
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host))
        {
            return "it must start with http:// or https://, for example http://192.0.2.10:5055.";
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return "use just the address, without ?, # or a user name.";
        }

        return null;
    }

    /// <summary>
    /// Why a pattern can't be used, or null when it can (empty means the app's own).
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The reason, or null.</returns>
    internal static string? PatternProblem(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return null;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
            return null;
        }
        catch (ArgumentException ex)
        {
            return "it isn't a valid pattern (" + ex.Message.Split('\n')[0].Trim() + ").";
        }
    }

    private static void AddPattern(List<SettingProblem> problems, string setting, string label, string? pattern)
    {
        if (PatternProblem(pattern) is string why)
        {
            problems.Add(new SettingProblem { Setting = setting, Message = $"{label}: {why}" });
        }
    }
}

/// <summary>
/// One reason a save from the settings page was refused.
/// </summary>
public class SettingProblem
{
    /// <summary>
    /// Gets or sets the setting's name.
    /// </summary>
    public string Setting { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets what's wrong, in plain words.
    /// </summary>
    public string Message { get; set; } = string.Empty;
}
