using Jellyfin.Plugin.Ororo.Badges;
using SkiaSharp;

namespace Jellyfin.Plugin.Ororo.Tests;

public sealed class PosterBadgeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ororo-badge-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Poster(int w, int h, SKColor color)
    {
        var path = Path.Combine(_dir, $"poster-{w}x{h}.png");
        using var bitmap = new SKBitmap(w, h);
        bitmap.Erase(color);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public void Draws_a_label_in_the_top_left_and_keeps_the_size()
    {
        var input = Poster(600, 900, new SKColor(200, 40, 40));
        var output = Path.Combine(_dir, "out", "badged.jpg");
        var size = PosterBadge.Render(input, output, "ORORO");
        Assert.Equal((600, 900), size);
        using var result = SKBitmap.Decode(output);
        Assert.Equal(600, result.Width);
        // The pill darkens the top-left corner; the rest of the poster is untouched.
        var corner = result.GetPixel(40, 45);
        var far = result.GetPixel(550, 850);
        Assert.True(corner.Red < 120, $"corner {corner}");
        Assert.True(far.Red > 180 && far.Green < 80, $"far {far}");
        Assert.False(File.Exists(output + ".tmp"));
    }

    [Fact]
    public void Undecodable_input_returns_null()
    {
        var bad = Path.Combine(_dir, "bad.jpg");
        File.WriteAllText(bad, "not an image");
        Assert.Null(PosterBadge.Render(bad, Path.Combine(_dir, "x.jpg"), "ORORO"));
    }

    [Fact]
    public void Writes_a_sample_for_visual_review()
    {
        var input = Poster(1000, 1500, new SKColor(40, 90, 160));
        var output = Path.Combine(AppContext.BaseDirectory, "badge-sample.jpg");
        Assert.NotNull(PosterBadge.Render(input, output, "ORORO"));
    }
}
