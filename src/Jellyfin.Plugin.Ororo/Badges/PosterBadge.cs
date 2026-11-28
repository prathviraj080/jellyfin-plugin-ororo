using SkiaSharp;

namespace Jellyfin.Plugin.Ororo.Badges;

/// <summary>
/// Draws a small source label ("ORORO" by default) onto a poster: a dark, semi-transparent pill with white bold text in
/// the top-left corner. Neutral styling on purpose (no Ororo logo, colours or fonts). Uses the SkiaSharp that Jellyfin
/// itself ships; nothing extra is bundled.
/// </summary>
public static class PosterBadge
{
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

        using var surface = SKSurface.Create(new SKImageInfo(original.Width, original.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.DrawBitmap(original, 0, 0);
        Draw(canvas, original.Width, original.Height, text);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        var tmp = outputPath + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using (var stream = File.Create(tmp))
        {
            data.SaveTo(stream);
        }

        File.Move(tmp, outputPath, overwrite: true);
        return (original.Width, original.Height);
    }

    private static void Draw(SKCanvas canvas, int width, int height, string text)
    {
        var shortSide = Math.Min(width, height);
        var fontSize = Math.Max(10f, shortSide * 0.075f);
        var margin = shortSide * 0.04f;
        var padX = fontSize * 0.55f;
        var padY = fontSize * 0.32f;

        using var typeface = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Bold) ?? SKTypeface.Default;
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
