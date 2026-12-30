using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// A disk cache shared by every device, for what the plugin fetches on the
/// app's behalf: TMDB pictures and answers, and Forgejo release lists and
/// update files. Each entry is a body file and a small metadata file under
/// Jellyfin's cache folder. When the total passes the size the admin picked
/// (<see cref="Configuration.PluginConfiguration.CacheMaxSizeMb"/>), the
/// entries used longest ago are removed until it is back under 90% of it.
/// A size of 0 turns the cache off.
/// </summary>
internal sealed class ServiceCache
{
    private const string BodySuffix = ".bin";
    private const string MetaSuffix = ".meta";

    private readonly string _root;
    private readonly Func<long> _maxBytes;
    private readonly object _trimLock = new();
    private long _totalBytes = -1;
    private int _trimming;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceCache"/> class.
    /// </summary>
    /// <param name="root">The folder entries are kept in.</param>
    /// <param name="maxBytes">The current size limit in bytes; 0 or less turns the cache off.</param>
    public ServiceCache(string root, Func<long> maxBytes)
    {
        _root = root;
        _maxBytes = maxBytes;
    }

    /// <summary>
    /// Gets the folder entries are kept in.
    /// </summary>
    public string Root => _root;

    /// <summary>
    /// Gets a value indicating whether the cache is on.
    /// </summary>
    public bool Enabled => _maxBytes() > 0;

    /// <summary>
    /// Looks up <paramref name="key"/>. A hit counts as a use, so it is kept
    /// longer when space runs out.
    /// </summary>
    /// <param name="key">The entry's key.</param>
    /// <param name="maxAge">How old the entry may be; null for no limit.</param>
    /// <returns>The entry, or null when there is none, it is too old, or the cache is off.</returns>
    public CacheHit? TryGet(string key, TimeSpan? maxAge)
    {
        if (!Enabled)
        {
            return null;
        }

        var (body, meta) = PathsFor(key);
        try
        {
            if (!File.Exists(body) || !File.Exists(meta))
            {
                return null;
            }

            var info = JsonSerializer.Deserialize<EntryInfo>(File.ReadAllText(meta));
            if (info == null)
            {
                return null;
            }

            if (maxAge.HasValue && DateTime.UtcNow - info.StoredUtc > maxAge.Value)
            {
                return null;
            }

            // The body's write time is the "last used" time the trim sorts by.
            File.SetLastWriteTimeUtc(body, DateTime.UtcNow);
            return new CacheHit(body, info.ContentType);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Stores <paramref name="content"/> under <paramref name="key"/>,
    /// replacing what was there.
    /// </summary>
    /// <param name="key">The entry's key.</param>
    /// <param name="contentType">The content type to answer with later.</param>
    /// <param name="content">The body.</param>
    /// <returns>True when it was stored.</returns>
    public bool Put(string key, string contentType, byte[] content)
    {
        if (!Enabled || content.LongLength > _maxBytes())
        {
            return false;
        }

        var temp = NewTempFile();
        try
        {
            File.WriteAllBytes(temp, content);
            return Adopt(key, contentType, temp) != null;
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>
    /// Moves an already-written file into the cache under
    /// <paramref name="key"/> (for large downloads written to
    /// <see cref="NewTempFile"/> first). The file is left where it is when it
    /// can't be stored, so the caller still owns it then.
    /// </summary>
    /// <param name="key">The entry's key.</param>
    /// <param name="contentType">The content type to answer with later.</param>
    /// <param name="tempFile">The file to move in.</param>
    /// <returns>The stored entry's body path, or null when it wasn't stored.</returns>
    public string? Adopt(string key, string contentType, string tempFile)
    {
        if (!Enabled)
        {
            return null;
        }

        try
        {
            var size = new FileInfo(tempFile).Length;
            if (size > _maxBytes())
            {
                return null;
            }

            var (body, meta) = PathsFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(body)!);
            var previous = SizeOf(body) + SizeOf(meta);
            File.Move(tempFile, body, overwrite: true);
            var metaJson = JsonSerializer.Serialize(new EntryInfo { ContentType = contentType, StoredUtc = DateTime.UtcNow });
            File.WriteAllText(meta, metaJson);
            Add(size + Encoding.UTF8.GetByteCount(metaJson) - previous);
            TrimInBackground();
            return body;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A new, empty file path inside the cache folder, for writing a large
    /// download before <see cref="Adopt"/>; same disk, so the move is cheap.
    /// </summary>
    /// <returns>The path.</returns>
    public string NewTempFile()
    {
        var dir = Path.Combine(_root, "tmp");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// The current size and number of entries.
    /// </summary>
    /// <returns>Bytes used and entry count.</returns>
    public (long Bytes, int Entries) Stats()
    {
        if (!Directory.Exists(_root))
        {
            return (0, 0);
        }

        var files = EntryFiles().ToList();
        var bytes = files.Sum(f => f.Length);
        Interlocked.Exchange(ref _totalBytes, bytes);
        return (bytes, files.Count(f => f.Name.EndsWith(BodySuffix, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Removes every entry.
    /// </summary>
    public void Clear()
    {
        lock (_trimLock)
        {
            if (Directory.Exists(_root))
            {
                // tmp holds downloads still being written; they move in or are removed by their own request.
                foreach (var dir in Directory.EnumerateDirectories(_root).Where(d => Path.GetFileName(d) != "tmp"))
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                    catch (IOException)
                    {
                        // A file in use (an update being sent) goes on the next clear or trim.
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }

            Interlocked.Exchange(ref _totalBytes, -1);
        }
    }

    /// <summary>
    /// Removes the least recently used entries until the cache is back under
    /// 90% of its limit. Runs on the caller's thread; see <see cref="TrimInBackground"/>.
    /// </summary>
    public void Trim()
    {
        lock (_trimLock)
        {
            var max = _maxBytes();
            var target = max <= 0 ? 0 : max / 10 * 9;
            var (total, _) = Stats();
            if (max > 0 && total <= max)
            {
                return;
            }

            var bodies = EntryFiles()
                .Where(f => f.Name.EndsWith(BodySuffix, StringComparison.Ordinal))
                .OrderBy(f => f.LastWriteTimeUtc)
                .ToList();
            foreach (var body in bodies)
            {
                if (total <= target)
                {
                    break;
                }

                var meta = Path.ChangeExtension(body.FullName, MetaSuffix);
                var freed = body.Length + SizeOf(meta);
                if (TryDelete(body.FullName))
                {
                    TryDelete(meta);
                    total -= freed;
                }
            }

            Interlocked.Exchange(ref _totalBytes, total);
            RemoveAbandonedTempFiles();
        }
    }

    private void RemoveAbandonedTempFiles()
    {
        var dir = Path.Combine(_root, "tmp");
        if (!Directory.Exists(dir))
        {
            return;
        }

        foreach (var file in new DirectoryInfo(dir).EnumerateFiles().Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)))
        {
            TryDelete(file.FullName);
        }
    }

    /// <summary>
    /// The cache key for a URL-like string: a SHA-256 of it, so any text is safe as a file name.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Lowercase hex.</returns>
    internal static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private void TrimInBackground()
    {
        var max = _maxBytes();
        if (Interlocked.Read(ref _totalBytes) <= max && Interlocked.Read(ref _totalBytes) >= 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _trimming, 1) == 1)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                Trim();
            }
            finally
            {
                Interlocked.Exchange(ref _trimming, 0);
            }
        });
    }

    private void Add(long delta)
    {
        if (Interlocked.Read(ref _totalBytes) < 0)
        {
            // Not counted yet since start-up or a clear: count once.
            Stats();
            return;
        }

        Interlocked.Add(ref _totalBytes, delta);
    }

    private (string Body, string Meta) PathsFor(string key)
    {
        var hash = Hash(key);
        var dir = Path.Combine(_root, hash.Substring(0, 2));
        return (Path.Combine(dir, hash + BodySuffix), Path.Combine(dir, hash + MetaSuffix));
    }

    private System.Collections.Generic.IEnumerable<FileInfo> EntryFiles()
    {
        if (!Directory.Exists(_root))
        {
            return Enumerable.Empty<FileInfo>();
        }

        return new DirectoryInfo(_root)
            .EnumerateDirectories()
            .Where(d => d.Name != "tmp")
            .SelectMany(d => d.EnumerateFiles());
    }

    private static long SizeOf(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// A cached entry.
    /// </summary>
    /// <param name="BodyPath">The body file.</param>
    /// <param name="ContentType">The content type it was stored with.</param>
    internal sealed record CacheHit(string BodyPath, string ContentType);

    private sealed class EntryInfo
    {
        public string ContentType { get; set; } = "application/octet-stream";

        public DateTime StoredUtc { get; set; }
    }
}
