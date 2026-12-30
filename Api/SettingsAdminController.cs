using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The settings page's own way to read and save the settings, and to list the people on the
/// server, so the page depends only on this plugin's API (not on Jellyfin's plugin-configuration
/// API) and can later move out of the dashboard. Administrators only. What the app reads
/// (<c>/ScrunchSync/v1/keys</c> and the rest) is separate and doesn't change with this.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/admin")]
[Produces("application/json")]
[Authorize(Policy = Policies.RequiresElevation)]
public class SettingsAdminController : ControllerBase
{
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsAdminController"/> class.
    /// </summary>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    public SettingsAdminController(IUserManager userManager)
    {
        _userManager = userManager;
    }

    /// <summary>
    /// Every setting, in the shape the plugin stores them, except the ones the plugin writes
    /// itself (the Send to &amp; Remote secret). Service keys are empty; <c>SecretsSet</c> says
    /// which are set.
    /// </summary>
    /// <returns>The settings.</returns>
    [HttpGet("settings")]
    public ActionResult<JsonObject> GetSettings() =>
        AdminSettings.ForPageJson(Plugin.Instance!.Configuration);

    /// <summary>
    /// Saves the settings the body names, in the shape <see cref="GetSettings"/> gives; every
    /// other setting keeps the server's value, so a page can send one area at a time, and a
    /// page that was open while the server changed something of its own (a key reset) can't
    /// undo it. A setting sent as null is left as it is, and so is a service key sent empty;
    /// <c>ClearSecrets</c> (a list of key names) removes keys.
    /// </summary>
    /// <param name="body">A JSON object of settings.</param>
    /// <returns>The settings as saved.</returns>
    [HttpPost("settings")]
    public ActionResult<JsonObject> SaveSettings([FromBody] JsonElement body)
    {
        var problems = new List<SettingProblem>();
        var saved = Plugin.Instance!.ReplaceConfiguration(current => AdminSettings.Apply(current, body, out problems));
        if (problems.Count > 0)
        {
            // Nothing was saved; the page shows each message beside its setting.
            return BadRequest(new SaveProblems { Problems = problems });
        }

        if (saved == null)
        {
            return BadRequest("The settings must be a JSON object of settings.");
        }

        return AdminSettings.ForPageJson(saved);
    }

    /// <summary>
    /// The people on this server, by name, for the page's per-person settings, with when each
    /// one's Scrunchee last synced and from which devices.
    /// </summary>
    /// <returns>Everyone, including disabled and hidden users.</returns>
    [HttpGet("people")]
    public ActionResult<List<AdminPerson>> GetPeople() =>
        _userManager.GetUsers()
            .OrderBy(u => u.Username)
            .Select(u =>
            {
                var devices = PeopleSeenStore.For(u.Id);
                var latest = devices.FirstOrDefault();
                return new AdminPerson
                {
                    Id = u.Id,
                    Name = u.Username,
                    IsAdministrator = u.HasPermission(PermissionKind.IsAdministrator),
                    LastSync = latest?.LastSync,
                    AppVersion = latest?.AppVersion ?? string.Empty,
                    DeviceName = latest?.DeviceName ?? string.Empty,
                    Devices = devices.Select(d => new AdminPersonDevice { DeviceName = d.DeviceName, AppVersion = d.AppVersion, LastSync = d.LastSync }).ToList(),
                };
            })
            .ToList();

    /// <summary>
    /// What the settings page's About shows: the plugin's version, as running.
    /// </summary>
    /// <returns>The version.</returns>
    [HttpGet("about")]
    public ActionResult<AboutPlugin> GetAbout() => new AboutPlugin { Version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? string.Empty };

    /// <summary>
    /// People the settings or hidden titles still hold who are no longer on this server
    /// (SYNC-13), with their old name and what is kept for them.
    /// </summary>
    /// <returns>One entry per person, by name.</returns>
    [HttpGet("people/gone")]
    public ActionResult<List<GonePerson>> GetGone() =>
        GonePeople.Find(Plugin.Instance!.Configuration, OnServer(), HiddenTitlesStore.ReadAll());

    /// <summary>
    /// Removes everything kept for these people, who are no longer on this server: their own
    /// settings, Scrob keys, Seerr accounts, places on the lists of people, hidden titles and
    /// devices seen. Anyone in the list who is on the server is left alone.
    /// </summary>
    /// <param name="body">The ids, as <see cref="GetGone"/> listed them.</param>
    /// <returns>Who is still kept afterwards (nobody, unless someone else was removed meanwhile).</returns>
    [HttpPost("people/gone/clean-up")]
    public ActionResult<List<GonePerson>> CleanUpGone([FromBody] GoneCleanUp? body)
    {
        var onServer = OnServer();
        var ids = (body?.Ids ?? new List<Guid>()).Where(id => id != Guid.Empty && !onServer.Contains(id)).ToHashSet();
        if (ids.Count > 0)
        {
            Plugin.Instance!.ChangeConfiguration(config => GonePeople.Remove(config, ids));
            foreach (var id in ids)
            {
                HiddenTitlesStore.Forget(id);
                PeopleSeenStore.Forget(id);
            }
        }

        return GetGone();
    }

    private HashSet<Guid> OnServer() => _userManager.GetUsers().Select(u => u.Id).ToHashSet();

    /// <summary>
    /// "Preview as this person": what this person's app receives at its next sync, read-only,
    /// each value marked as the server default or set for them. Keys show only whether they
    /// are set.
    /// </summary>
    /// <param name="userId">The person.</param>
    /// <returns>One entry per value the app receives.</returns>
    [HttpGet("people/{userId}/preview")]
    public ActionResult<List<PreviewValue>> Preview([FromRoute] Guid userId)
    {
        var user = _userManager.GetUserById(userId);
        if (user == null)
        {
            return NotFound("There's no such person on this server.");
        }

        return PersonPreview.For(Plugin.Instance!.Configuration, userId, user.HasPermission(PermissionKind.IsAdministrator));
    }
}

/// <summary>
/// The plugin, as the settings page's About shows it.
/// </summary>
public class AboutPlugin
{
    /// <summary>Gets or sets the version that is running, for example 1.0.4.0.</summary>
    public string Version { get; set; } = string.Empty;
}

/// <summary>
/// Why a save from the settings page was refused (HTTP 400).
/// </summary>
public class SaveProblems
{
    /// <summary>
    /// Gets or sets the problems, one per setting.
    /// </summary>
    public List<SettingProblem> Problems { get; set; } = new();
}

/// <summary>
/// One person on the server, as the settings page lists them.
/// </summary>
public class AdminPerson
{
    /// <summary>
    /// Gets or sets the Jellyfin user id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the user name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether they are a Jellyfin administrator.
    /// </summary>
    public bool IsAdministrator { get; set; }

    /// <summary>
    /// Gets or sets when their Scrunchee last synced (UTC), or null when it never has.
    /// </summary>
    public DateTime? LastSync { get; set; }

    /// <summary>
    /// Gets or sets the app version of their most recent sync (empty when not known).
    /// </summary>
    public string AppVersion { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the device of their most recent sync (empty when not known).
    /// </summary>
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets every device they synced from, the most recent first.
    /// </summary>
    public List<AdminPersonDevice> Devices { get; set; } = new();
}

/// <summary>
/// One device a person's Scrunchee synced from.
/// </summary>
public class AdminPersonDevice
{
    /// <summary>
    /// Gets or sets the device's name (empty when not known).
    /// </summary>
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the app version (empty when not known).
    /// </summary>
    public string AppVersion { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets when it last synced (UTC).
    /// </summary>
    public DateTime LastSync { get; set; }
}
