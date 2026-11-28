using SkiaSharp;

namespace Jellyfin.Plugin.Ororo.Badges;

/// <summary>
/// Draws a small source label ("ORORO" by default) onto a poster: a dark, semi-transparent pill with white bold text in
/// the top-left corner. Neutral styling on purpose (no Ororo logo, colours or fonts). Uses the SkiaSharp that Jellyfin
/// itself ships; nothing extra is bundled.
/// </summary>
public static class PosterBadge
{
    /// <summary>Bump when the rendering changes: every badge is re-rendered once. 2 = downscaled output, JPEG 85.</summary>
    public const int TemplateVersion = 2;

    /// <summary>Largest output height for portrait images (posters).</summary>
    public const int MaxPortraitHeight = 1000;

    /// <summary>Largest output width for landscape images (episode stills, thumbs).</summary>
    public const int MaxLandscapeWidth = 1280;

    // One shared typeface: SKTypeface.Default is a shared instance and must never be disposed.
    private static readonly Lazy<SKTypeface> Typeface = new(() => SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Bold) ?? SKTypeface.Default);

    /// <summary>Renders <paramref name="text"/> onto the image at <paramref name="inputPath"/>.</summary>
    /// <param name="inputPath">The original poster (any format Skia decodes).</param>
    /// <param name="outputPath">Where to write the badged JPEG.</param>
    /// <param name="text">The label.</param>
    /// <returns>The output size, or null if the input couldn't be decoded.</returns>
    public static (int Width, int Height)? Render(string inputPath, string outputPath, string text)
    {
        using var original = SKBitmap.Decode(inputPath);
        if (original is null || original.Width < 16 || original.Height < 16)
        {
            return null;
        }

        // Jellyfin resizes for clients anyway: store a moderate size, not a full-size copy (saves ~3–4× disk on a NAS).
        var scale = original.Height >= original.Width
            ? Math.Min(1.0, (double)MaxPortraitHeight / original.Height)
            : Math.Min(1.0, (double)MaxLandscapeWidth / original.Width);
        var width = Math.Max(1, (int)Math.Round(original.Width * scale));
        var height = Math.Max(1, (int)Math.Round(original.Height * scale));

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        using (var source = SKImage.FromBitmap(original))
        {
            canvas.DrawImage(source, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        Draw(canvas, width, height, text);
        canvas.Flush();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        var tmp = outputPath + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using (var stream = File.Create(tmp))
        {
            data.SaveTo(stream);
        }

        File.Move(tmp, outputPath, overwrite: true);
        return (width, height);
    }

    private static void Draw(SKCanvas canvas, int width, int height, string text)
    {
        var shortSide = Math.Min(width, height);
        var fontSize = Math.Max(10f, shortSide * 0.075f);
        var margin = shortSide * 0.04f;
        var padX = fontSize * 0.55f;
        var padY = fontSize * 0.32f;

        var typeface = Typeface.Value;
        using var font = new SKFont(typeface, fontSize) { Edging = SKFontEdging.Antialias, Embolden = typeface.FontStyle.Weight < 600 };
        var textWidth = font.MeasureText(text);
        font.GetFontMetrics(out var metrics);
        var textHeight = metrics.CapHeight > 0 ? metrics.CapHeight : fontSize * 0.7f;

        var rect = new SKRect(margin, margin, margin + textWidth + (2 * padX), margin + textHeight + (2 * padY));
        var radius = rect.Height / 2;

        using (var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 90), IsAntialias = true, ImageFilter = SKImageFilter.CreateBlur(fontSize * 0.15f, fontSize * 0.15f) })
        {
            canvas.DrawRoundRect(rect, radius, radius, shadow);
        }

        using (var fill = new SKPaint { Color = new SKColor(16, 16, 16, 200), IsAntialias = true })
        {
            canvas.DrawRoundRect(rect, radius, radius, fill);
        }

        using (var border = new SKPaint { Color = new SKColor(255, 255, 255, 90), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, fontSize * 0.06f) })
        {
            canvas.DrawRoundRect(rect, radius, radius, border);
        }

        using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(text, rect.Left + padX, rect.Top + padY + textHeight, SKTextAlign.Left, font, textPaint);
    }
}
