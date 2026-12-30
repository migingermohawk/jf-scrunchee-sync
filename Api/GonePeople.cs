using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Jellyfin.Plugin.ScrunchSync.Configuration;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// People the settings still hold who are no longer on the server (SYNC-13): their own
/// settings, Scrob key, Seerr account, places on the lists of people (request managers,
/// Pre-release) and hidden titles stay after Jellyfin deletes the user, under their old name.
/// </summary>
internal static class GonePeople
{
    /// <summary>
    /// Everyone the settings or the hidden titles mention who isn't one of <paramref name="onServer"/>.
    /// </summary>
    /// <param name="config">Plugin configuration (not changed).</param>
    /// <param name="onServer">The ids of the users on the server now.</param>
    /// <param name="hidden">Everyone's hidden titles.</param>
    /// <returns>One entry per person, by name.</returns>
    public static List<GonePerson> Find(PluginConfiguration config, ISet<Guid> onServer, IEnumerable<UserHiddenTitles> hidden)
    {
        var found = new Dictionary<Guid, GonePerson>();
        GonePerson Entry(Guid id)
        {
            if (!found.TryGetValue(id, out var person))
            {
                person = new GonePerson { Id = id };
                found[id] = person;
            }

            return person;
        }

        foreach (var property in PerPersonProperties)
        {
            switch (property.GetValue(config))
            {
                case List<Guid> people:
                    foreach (var id in people.Where(id => id != Guid.Empty && !onServer.Contains(id)).Distinct())
                    {
                        Entry(id).Settings++;
                    }

                    break;
                case IList records:
                    var type = property.PropertyType.GetGenericArguments()[0];
                    var userId = type.GetProperty("UserId")!;
                    var userName = type.GetProperty("UserName");
                    foreach (var record in records)
                    {
                        var id = (Guid)userId.GetValue(record)!;
                        if (id == Guid.Empty || onServer.Contains(id))
                        {
                            continue;
                        }

                        var person = Entry(id);
                        if (string.IsNullOrWhiteSpace(person.Name) && userName?.GetValue(record) is string name && !string.IsNullOrWhiteSpace(name))
                        {
                            person.Name = name.Trim();
                        }

                        switch (property.Name)
                        {
                            case nameof(PluginConfiguration.UserScrobKeys):
                                person.ScrobKey = true;
                                break;
                            case nameof(PluginConfiguration.UserSeerrLinks):
                                person.SeerrAccount = true;
                                break;
                            default:
                                person.Settings++;
                                break;
                        }
                    }

                    break;
            }
        }

        foreach (var lists in hidden.Where(h => h.UserId != Guid.Empty && !onServer.Contains(h.UserId)))
        {
            Entry(lists.UserId).HiddenTitles = lists.NotInterested.Count + lists.MarkedWatched.Count;
        }

        return found.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id).ToList();
    }

    /// <summary>
    /// Takes these people out of the configuration, in place: every per-person record with
    /// their id, and their place in every list of people.
    /// </summary>
    /// <param name="config">Plugin configuration (changed).</param>
    /// <param name="ids">The people.</param>
    /// <returns>Whether anything was removed.</returns>
    public static bool Remove(PluginConfiguration config, ISet<Guid> ids)
    {
        var removed = false;
        foreach (var property in PerPersonProperties)
        {
            switch (property.GetValue(config))
            {
                case List<Guid> people:
                    removed |= people.RemoveAll(ids.Contains) > 0;
                    break;
                case IList records:
                    var userId = property.PropertyType.GetGenericArguments()[0].GetProperty("UserId")!;
                    for (var i = records.Count - 1; i >= 0; i--)
                    {
                        if (ids.Contains((Guid)userId.GetValue(records[i])!))
                        {
                            records.RemoveAt(i);
                            removed = true;
                        }
                    }

                    break;
            }
        }

        return removed;
    }

    /// <summary>
    /// The settings that hold people: lists of user ids, and lists of records with a UserId.
    /// </summary>
    private static IEnumerable<PropertyInfo> PerPersonProperties =>
        typeof(PluginConfiguration).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
            .Where(p =>
            {
                var item = p.PropertyType.GetGenericArguments()[0];
                return item == typeof(Guid) || item.GetProperty("UserId")?.PropertyType == typeof(Guid);
            });
}

/// <summary>
/// Someone the settings still hold who is no longer on the server, and what is kept for them.
/// </summary>
public class GonePerson
{
    /// <summary>Gets or sets their old Jellyfin user id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the name kept with their settings; empty when none was kept.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets how many of the per-person settings and lists of people hold them.</summary>
    public int Settings { get; set; }

    /// <summary>Gets or sets a value indicating whether a Scrob key is kept for them.</summary>
    public bool ScrobKey { get; set; }

    /// <summary>Gets or sets a value indicating whether a Seerr account is paired with them.</summary>
    public bool SeerrAccount { get; set; }

    /// <summary>Gets or sets how many titles they hid in Discovery.</summary>
    public int HiddenTitles { get; set; }
}

/// <summary>
/// Which of the people no longer on the server to clean up.
/// </summary>
public class GoneCleanUp
{
    /// <summary>Gets or sets their ids, as the page listed them; anyone still on the server is skipped.</summary>
    public List<Guid> Ids { get; set; } = new();
}
