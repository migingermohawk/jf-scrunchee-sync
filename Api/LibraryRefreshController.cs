using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Lets chosen non-admin users start a library scan from the app (app.
/// Checks, from the caller's own authenticated
/// Jellyfin session, that they're an admin or allowed by the server /
/// per-user "Allow library refresh" setting, then queues Jellyfin's own
/// "Scan Media Library" scheduled task - the same one the admin dashboard
/// runs, so it shows there like any scan. A scan is server-wide, so a
/// request while one is running just reports its progress, and non-admins
/// wait out a server-wide cooldown after any scan plus their own per-user
/// one.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/library")]
[Produces("application/json")]
[Authorize]
public class LibraryRefreshController : ControllerBase
{
    /// <summary>Jellyfin's "Scan Media Library" task key (<c>RefreshMediaLibraryTask</c>).</summary>
    private const string ScanTaskKey = "RefreshLibrary";

    /// <summary>After any scan finishes, non-admins wait this long before starting another.</summary>
    private static readonly TimeSpan ServerCooldown = TimeSpan.FromMinutes(5);

    /// <summary>Between one non-admin user's own requests.</summary>
    private static readonly TimeSpan UserCooldown = TimeSpan.FromMinutes(15);

    private static readonly ConcurrentDictionary<Guid, DateTime> LastRequestByUser = new();

    /// <summary>One library's scan or metadata refresh, running or last finished.</summary>
    private static readonly ConcurrentDictionary<Guid, LibraryRun> RunsByLibrary = new();

    private readonly IAuthorizationContext _authContext;
    private readonly ITaskManager _taskManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<LibraryRefreshController> _logger;
    private readonly Func<Folder, User, bool> _canSee;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryRefreshController"/> class.
    /// </summary>
    /// <param name="authContext">Instance of the <see cref="IAuthorizationContext"/> interface.</param>
    /// <param name="taskManager">Instance of the <see cref="ITaskManager"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{LibraryRefreshController}"/> interface.</param>
    public LibraryRefreshController(
        IAuthorizationContext authContext,
        ITaskManager taskManager,
        ILibraryManager libraryManager,
        IFileSystem fileSystem,
        ILogger<LibraryRefreshController> logger)
        : this(authContext, taskManager, libraryManager, fileSystem, logger, (folder, user) => folder.IsVisibleStandalone(user))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryRefreshController"/> class, with
    /// the check of whether a person can see a library given (tests).
    /// </summary>
    /// <param name="authContext">Instance of the <see cref="IAuthorizationContext"/> interface.</param>
    /// <param name="taskManager">Instance of the <see cref="ITaskManager"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{LibraryRefreshController}"/> interface.</param>
    /// <param name="canSee">Whether the person can see the library (Jellyfin's own check).</param>
    internal LibraryRefreshController(
        IAuthorizationContext authContext,
        ITaskManager taskManager,
        ILibraryManager libraryManager,
        IFileSystem fileSystem,
        ILogger<LibraryRefreshController> logger,
        Func<Folder, User, bool> canSee)
    {
        _authContext = authContext;
        _taskManager = taskManager;
        _libraryManager = libraryManager;
        _fileSystem = fileSystem;
        _logger = logger;
        _canSee = canSee;
    }

    /// <summary>
    /// Resolves whether a non-admin user may start a library scan: their own
    /// override ("allow"/"deny") if set, else the server default.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userOverride">The caller's content-defaults override, if any.</param>
    /// <returns>True if allowed.</returns>
    public static bool IsAllowed(PluginConfiguration config, UserContentDefaults? userOverride) =>
        ChoicePolicy.AllowDeny(userOverride?.LibraryRefreshOverride, config.AllowLibraryRefresh);

    /// <summary>
    /// Which folder a caller may scan or refresh on its own (SYNC-02): an administrator any
    /// folder; anyone else only a library they can see, never the root of every library or
    /// a folder inside one, and never a library hidden from them.
    /// </summary>
    /// <param name="isAdmin">Whether the caller is an administrator.</param>
    /// <param name="isFolder">Whether the id is a folder at all.</param>
    /// <param name="isLibrary">Whether the folder is a library (a collection folder).</param>
    /// <param name="canSee">Whether the caller can see that library.</param>
    /// <returns>True if allowed.</returns>
    public static bool MayUseFolder(bool isAdmin, bool isFolder, bool isLibrary, bool canSee) =>
        isFolder && (isAdmin || (isLibrary && canSee));

    /// <summary>
    /// The scan's state now: running and how far, when the last one
    /// finished, and how long until this caller may start another.
    /// </summary>
    /// <returns>The scan status.</returns>
    [HttpGet("refresh")]
    public async Task<ActionResult<LibraryRefreshStatus>> GetStatus()
    {
        var caller = await ResolveCallerAsync().ConfigureAwait(false);
        if (caller.Error != null)
        {
            return caller.Error;
        }

        var task = FindScanTask();
        if (task == null)
        {
            return StatusCode(503, "Jellyfin's library scan task wasn't found.");
        }

        return Status(task, caller, started: false);
    }

    /// <summary>
    /// Starts a library scan, or reports the one already running. Refused
    /// (with the time left) during a cooldown.
    /// </summary>
    /// <returns>The scan status, with <c>Started</c> true if this call queued it.</returns>
    [HttpPost("refresh")]
    public async Task<ActionResult<LibraryRefreshStatus>> Refresh()
    {
        var caller = await ResolveCallerAsync().ConfigureAwait(false);
        if (caller.Error != null)
        {
            return caller.Error;
        }

        var task = FindScanTask();
        if (task == null)
        {
            return StatusCode(503, "Jellyfin's library scan task wasn't found.");
        }

        if (task.State != TaskState.Idle)
        {
            return Status(task, caller, started: false);
        }

        var wait = CooldownLeft(task, caller);
        if (wait > TimeSpan.Zero)
        {
            return StatusCode(429, Status(task, caller, started: false));
        }

        LastRequestByUser[caller.UserId] = DateTime.UtcNow;
        // Queued, not awaited: the scan runs on Jellyfin's own task queue.
        _taskManager.QueueScheduledTask(task.ScheduledTask, new TaskOptions());
        return Status(task, caller, started: true);
    }


    /// <summary>
    /// One library's scan or metadata refresh now: running and how far, when
    /// it last finished, and how long until this caller may start another.
    /// </summary>
    /// <param name="libraryId">The library (Jellyfin view) id.</param>
    /// <returns>The library's status.</returns>
    [HttpGet("{libraryId}/refresh")]
    public async Task<ActionResult<LibraryRefreshStatus>> GetLibraryStatus([FromRoute] Guid libraryId)
    {
        var caller = await ResolveCallerAsync().ConfigureAwait(false);
        if (caller.Error != null)
        {
            return caller.Error;
        }

        if (FolderFor(libraryId, caller) == null)
        {
            return NotFound("That library wasn't found.");
        }

        return LibraryStatus(libraryId, caller, started: false);
    }

    /// <summary>
    /// Starts a scan or metadata refresh of just this library, or reports
    /// the one already running on it. <c>mode=scan</c> looks for new and
    /// changed files; <c>mode=metadata</c> also searches for missing
    /// metadata and images (existing metadata is not replaced). Refused with
    /// the time left during a non-admin's cooldown.
    /// </summary>
    /// <param name="libraryId">The library (Jellyfin view) id.</param>
    /// <param name="mode">"scan" (default) or "metadata".</param>
    /// <returns>The library's status, with <c>Started</c> true if this call began it.</returns>
    [HttpPost("{libraryId}/refresh")]
    public async Task<ActionResult<LibraryRefreshStatus>> RefreshLibrary([FromRoute] Guid libraryId, [FromQuery] string? mode)
    {
        var caller = await ResolveCallerAsync().ConfigureAwait(false);
        if (caller.Error != null)
        {
            return caller.Error;
        }

        var wantMetadata = string.Equals(mode, "metadata", StringComparison.OrdinalIgnoreCase);
        if (!wantMetadata && !string.IsNullOrEmpty(mode) && !string.Equals(mode, "scan", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("mode must be \"scan\" or \"metadata\".");
        }

        if (FolderFor(libraryId, caller) is not Folder folder)
        {
            return NotFound("That library wasn't found.");
        }

        var run = RunsByLibrary.GetOrAdd(libraryId, _ => new LibraryRun());
        lock (run)
        {
            if (run.Running)
            {
                return LibraryStatus(libraryId, caller, started: false);
            }

            if (LibraryCooldownLeft(run, caller) > TimeSpan.Zero)
            {
                return StatusCode(429, LibraryStatus(libraryId, caller, started: false));
            }

            run.Running = true;
            run.Progress = 0;
        }

        LastRequestByUser[caller.UserId] = DateTime.UtcNow;
        var options = new MetadataRefreshOptions(new DirectoryService(_fileSystem));
        if (wantMetadata)
        {
            options.MetadataRefreshMode = MetadataRefreshMode.FullRefresh;
            options.ImageRefreshMode = MetadataRefreshMode.FullRefresh;
        }

        // Not awaited: the work runs in the background, outliving this request.
        _ = Task.Run(async () =>
        {
            try
            {
                var progress = new Progress<double>(value => run.Progress = value);
                await folder.ValidateChildren(progress, options, recursive: true, allowRemoveRoot: false, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Library {LibraryId} {Mode} failed", libraryId, wantMetadata ? "metadata refresh" : "scan");
            }
            finally
            {
                lock (run)
                {
                    run.Running = false;
                    run.LastFinishedUtc = DateTime.UtcNow;
                }
            }
        });

        return LibraryStatus(libraryId, caller, started: true);
    }

    /// <summary>
    /// The folder with this id when the caller may use it (<see cref="MayUseFolder"/>), else
    /// null; a library hidden from them reads as not found, like one that doesn't exist.
    /// </summary>
    private Folder? FolderFor(Guid libraryId, Caller caller)
    {
        var folder = _libraryManager.GetItemById(libraryId) as Folder;
        var isLibrary = folder is ICollectionFolder;
        var canSee = !caller.IsAdmin && isLibrary && caller.User != null && _canSee(folder!, caller.User);
        return MayUseFolder(caller.IsAdmin, folder != null, isLibrary, canSee) ? folder : null;
    }

    private IScheduledTaskWorker? FindScanTask() =>
        _taskManager.ScheduledTasks.FirstOrDefault(t => t.ScheduledTask.Key == ScanTaskKey)
        ?? _taskManager.ScheduledTasks.FirstOrDefault(t => t.Name == "Scan Media Library");

    private static TimeSpan LibraryCooldownLeft(LibraryRun run, Caller caller)
    {
        if (caller.IsAdmin)
        {
            return TimeSpan.Zero;
        }

        var now = DateTime.UtcNow;
        var server = run.LastFinishedUtc is DateTime ended ? ended + ServerCooldown - now : TimeSpan.Zero;
        var user = LastRequestByUser.TryGetValue(caller.UserId, out var last) ? last + UserCooldown - now : TimeSpan.Zero;
        var left = server > user ? server : user;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    private static LibraryRefreshStatus LibraryStatus(Guid libraryId, Caller caller, bool started)
    {
        RunsByLibrary.TryGetValue(libraryId, out var run);
        var running = started || (run?.Running ?? false);
        return new LibraryRefreshStatus
        {
            State = running ? "running" : "idle",
            Progress = running ? (started ? 0 : run?.Progress) : null,
            LastFinishedUtc = run?.LastFinishedUtc,
            CooldownSeconds = started
                ? (int)(caller.IsAdmin ? 0 : UserCooldown.TotalSeconds)
                : (run == null ? 0 : (int)Math.Ceiling(LibraryCooldownLeft(run, caller).TotalSeconds)),
            Started = started,
        };
    }

    private sealed class LibraryRun
    {
        public bool Running { get; set; }

        public double Progress { get; set; }

        public DateTime? LastFinishedUtc { get; set; }
    }

    private static TimeSpan CooldownLeft(IScheduledTaskWorker task, Caller caller)
    {
        if (caller.IsAdmin)
        {
            return TimeSpan.Zero;
        }

        var now = DateTime.UtcNow;
        var server = task.LastExecutionResult?.EndTimeUtc is DateTime ended ? ended + ServerCooldown - now : TimeSpan.Zero;
        var user = LastRequestByUser.TryGetValue(caller.UserId, out var last) ? last + UserCooldown - now : TimeSpan.Zero;
        var left = server > user ? server : user;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    private static LibraryRefreshStatus Status(IScheduledTaskWorker task, Caller caller, bool started) => new()
    {
        State = started
            ? "running"
            : task.State switch
            {
                TaskState.Running => "running",
                TaskState.Cancelling => "cancelling",
                _ => "idle",
            },
        Progress = started ? 0 : task.CurrentProgress,
        LastFinishedUtc = task.LastExecutionResult?.EndTimeUtc,
        CooldownSeconds = started ? (int)(caller.IsAdmin ? 0 : UserCooldown.TotalSeconds) : (int)Math.Ceiling(CooldownLeft(task, caller).TotalSeconds),
        Started = started,
    };

    private async Task<Caller> ResolveCallerAsync()
    {
        var authInfo = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        var isAdmin = authInfo.User?.HasPermission(PermissionKind.IsAdministrator) ?? false;
        var config = Plugin.Instance!.Configuration;
        var contentOverride = config.UserContentDefaultsOverrides.FirstOrDefault(k => k.UserId == authInfo.UserId);
        if (!isAdmin && !IsAllowed(config, contentOverride))
        {
            return new Caller { Error = StatusCode(403, "Library refresh isn't enabled for this profile.") };
        }

        return new Caller { UserId = authInfo.UserId, IsAdmin = isAdmin, User = authInfo.User };
    }

    private sealed class Caller
    {
        public Guid UserId { get; init; }

        public bool IsAdmin { get; init; }

        public User? User { get; init; }

        public ActionResult? Error { get; init; }
    }
}

/// <summary>
/// The library scan's state for the app.
/// </summary>
public class LibraryRefreshStatus
{
    /// <summary>Gets or sets "idle", "running" or "cancelling".</summary>
    public string State { get; set; } = "idle";

    /// <summary>Gets or sets the running scan's progress, 0-100, or null when not running.</summary>
    public double? Progress { get; set; }

    /// <summary>Gets or sets when the last scan finished (UTC), if one has.</summary>
    public DateTime? LastFinishedUtc { get; set; }

    /// <summary>Gets or sets the seconds until this caller may start another scan (0 = now).</summary>
    public int CooldownSeconds { get; set; }

    /// <summary>Gets or sets a value indicating whether this call started the scan.</summary>
    public bool Started { get; set; }
}
