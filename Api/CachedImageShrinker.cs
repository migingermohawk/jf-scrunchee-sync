using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Model.Drawing;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Shrinks pictures kept in <see cref="ServiceCache"/> toward the size the
/// admin picked (<see cref="Configuration.PluginConfiguration.CacheImageTargetKb"/>),
/// the same way the NFO Manager shrinks artwork: Jellyfin's own image encoder
/// re-encodes at falling quality (90 down to 30), then at falling width,
/// until the file is at or under the target, or keeps the smallest attempt
/// when none gets there. Runs in the background after the original has been
/// stored and sent, so the first device to load a picture doesn't wait;
/// later loads get the smaller copy. At most two run at once.
/// </summary>
internal static class CachedImageShrinker
{
    private static readonly int[] QualityLadder = [90, 80, 70, 60, 50, 40, 30];

    private static readonly double[] WidthMultipliers = [1.0, 0.85, 0.7, 0.55, 0.4];

    private static readonly SemaphoreSlim Running = new(2);

    /// <summary>
    /// Queues the cached picture under <paramref name="cacheKey"/> to be shrunk.
    /// </summary>
    /// <param name="cache">The cache.</param>
    /// <param name="encoder">Jellyfin's image encoder.</param>
    /// <param name="cacheKey">The picture's cache key.</param>
    /// <param name="fileName">The picture's file name (its extension picks the format).</param>
    /// <param name="targetBytes">The target size; 0 or less leaves pictures as they are.</param>
    /// <param name="logger">Where failures are logged.</param>
    public static void Queue(ServiceCache cache, IImageEncoder encoder, string cacheKey, string fileName, long targetBytes, ILogger? logger)
    {
        if (targetBytes <= 0 || FormatFor(Path.GetExtension(fileName)) is null)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await Running.WaitAsync().ConfigureAwait(false);
            try
            {
                ShrinkCached(cache, encoder, cacheKey, Path.GetExtension(fileName), targetBytes, logger);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Shrinking cached picture {File} failed; the original stays.", fileName);
            }
            finally
            {
                Running.Release();
            }
        });
    }

    private static void ShrinkCached(ServiceCache cache, IImageEncoder encoder, string cacheKey, string extension, long targetBytes, ILogger? logger)
    {
        var hit = cache.TryGet(cacheKey, null);
        if (hit == null || new FileInfo(hit.BodyPath).Length <= targetBytes)
        {
            return;
        }

        // Work on a copy with the right extension (the encoder goes by it), then move it in.
        var work = cache.NewTempFile() + extension;
        try
        {
            File.Copy(hit.BodyPath, work, overwrite: true);
            if (TryShrink(encoder, work, targetBytes, logger))
            {
                cache.Adopt(cacheKey, hit.ContentType, work);
            }
        }
        finally
        {
            TryDelete(work);
        }
    }

    /// <summary>
    /// Re-encodes <paramref name="path"/> in place toward <paramref name="targetBytes"/>.
    /// </summary>
    /// <param name="encoder">Jellyfin's image encoder.</param>
    /// <param name="path">The picture, rewritten in place when a smaller copy is found.</param>
    /// <param name="targetBytes">The target size.</param>
    /// <param name="logger">Where failures are logged.</param>
    /// <returns>True when the file was made smaller.</returns>
    internal static bool TryShrink(IImageEncoder encoder, string path, long targetBytes, ILogger? logger)
    {
        var extension = Path.GetExtension(path);
        var format = FormatFor(extension);
        var original = new FileInfo(path);
        if (format is null || !original.Exists || original.Length <= targetBytes)
        {
            return false;
        }

        ImageDimensions size;
        try
        {
            size = encoder.GetImageSize(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException)
        {
            logger?.LogDebug(ex, "Could not read the size of {Path}.", path);
            return false;
        }

        var attempt = path + ".attempt" + extension;
        var best = path + ".best" + extension;
        var bestSize = original.Length;
        var haveBest = false;
        try
        {
            foreach (var widthMultiplier in WidthMultipliers)
            {
                int? maxWidth = widthMultiplier >= 1.0 ? null : (int)(size.Width * widthMultiplier);
                foreach (var quality in QualityLadder)
                {
                    TryDelete(attempt);
                    var options = new ImageProcessingOptions
                    {
                        Quality = quality,
                        MaxWidth = maxWidth,
                        // Must not be left null: the encoder enumerates it.
                        SupportedOutputFormats = [format.Value],
                    };
                    try
                    {
                        encoder.EncodeImage(path, original.LastWriteTimeUtc, attempt, true, null, quality, options, format.Value);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException)
                    {
                        logger?.LogDebug(ex, "Encoding {Path} at quality {Quality}/width {Width} failed.", path, quality, maxWidth);
                        continue;
                    }

                    var length = File.Exists(attempt) ? new FileInfo(attempt).Length : long.MaxValue;
                    if (length < bestSize)
                    {
                        bestSize = length;
                        File.Copy(attempt, best, overwrite: true);
                        haveBest = true;
                    }

                    if (length <= targetBytes)
                    {
                        File.Move(best, path, overwrite: true);
                        return true;
                    }
                }
            }

            // Never reached the target: keep the smallest attempt, if any was smaller.
            if (haveBest)
            {
                File.Move(best, path, overwrite: true);
                return true;
            }

            return false;
        }
        finally
        {
            TryDelete(attempt);
            TryDelete(best);
        }
    }

    private static ImageFormat? FormatFor(string extension) => extension.ToUpperInvariant() switch
    {
        ".JPG" or ".JPEG" => ImageFormat.Jpg,
        ".PNG" => ImageFormat.Png,
        ".WEBP" => ImageFormat.Webp,
        _ => null,
    };

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
