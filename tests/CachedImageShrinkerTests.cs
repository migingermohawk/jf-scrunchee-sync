using System;
using System.Collections.Generic;
using System.IO;
using Jellyfin.Plugin.ScrunchSync.Api;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Model.Drawing;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

public sealed class CachedImageShrinkerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "scrunchsync-shrink-" + Guid.NewGuid().ToString("N"));

    public CachedImageShrinkerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Picture(string name, int bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public void LowersQualityUntilItFits()
    {
        var encoder = new FakeEncoder();
        var path = Picture("poster.jpg", 200_000);

        Assert.True(CachedImageShrinker.TryShrink(encoder, path, 75_000, null));

        // Quality 90 and 80 are too big at full width (90k, 80k); 70 fits.
        Assert.Equal(70_000, new FileInfo(path).Length);
        Assert.Equal(new int?[] { null, null, null }, encoder.Widths.ToArray());
    }

    [Fact]
    public void NarrowsTheWidthWhenQualityAloneIsNotEnough()
    {
        var encoder = new FakeEncoder();
        var path = Picture("backdrop.jpg", 500_000);

        Assert.True(CachedImageShrinker.TryShrink(encoder, path, 25_000, null));

        // Quality 30 at full width is 30k; at 85% width quality 30 gives 25.5k, at 70% quality 30 gives 21k.
        Assert.True(new FileInfo(path).Length <= 25_000);
        Assert.Contains(700, encoder.Widths);
    }

    [Fact]
    public void KeepsTheSmallestAttemptWhenNothingFits()
    {
        var encoder = new FakeEncoder();
        var path = Picture("huge.jpg", 500_000);

        Assert.True(CachedImageShrinker.TryShrink(encoder, path, 1_000, null));
        Assert.Equal(12_000, new FileInfo(path).Length); // quality 30 at 40% width
    }

    [Fact]
    public void LeavesSmallPicturesAndOtherFormatsAlone()
    {
        var encoder = new FakeEncoder();
        Assert.False(CachedImageShrinker.TryShrink(encoder, Picture("small.jpg", 50_000), 100_000, null));
        Assert.False(CachedImageShrinker.TryShrink(encoder, Picture("logo.svg", 500_000), 100_000, null));
        Assert.Empty(encoder.Widths);
    }

    /// <summary>
    /// Output size = quality x 1000 bytes, scaled by width (1000 px wide).
    /// </summary>
    private sealed class FakeEncoder : IImageEncoder
    {
        public List<int?> Widths { get; } = new();

        public IReadOnlyCollection<string> SupportedInputFormats => new[] { "jpg", "png", "webp" };

        public IReadOnlyCollection<ImageFormat> SupportedOutputFormats => new[] { ImageFormat.Jpg, ImageFormat.Png, ImageFormat.Webp };

        public string Name => "fake";

        public bool IsImageMagick => false;

        public bool SupportsImageCollageCreation => false;

        public bool SupportsImageEncoding => true;

        public ImageDimensions GetImageSize(string path) => new(1000, 1500);

        public string GetImageBlurHash(int xComp, int yComp, string path) => string.Empty;

        public string EncodeImage(string inputPath, DateTime dateModified, string outputPath, bool autoOrient, ImageOrientation? orientation, int quality, ImageProcessingOptions options, ImageFormat outputFormat)
        {
            Widths.Add(options.MaxWidth);
            var width = options.MaxWidth ?? 1000;
            File.WriteAllBytes(outputPath, new byte[quality * width]);
            return outputPath;
        }

        public void CreateImageCollage(ImageCollageOptions options, string? libraryName)
        {
        }

        public void CreateSplashscreen(IReadOnlyList<string> posters, IReadOnlyList<string> backdrops)
        {
        }

        public int CreateTrickplayTile(ImageCollageOptions options, int quality, int imgWidth, int? imgHeight) => 0;
    }
}
