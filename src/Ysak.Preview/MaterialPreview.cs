using SkiaSharp;
using Ysak.Materials;

namespace Ysak.Preview;

public sealed class MaterialPreview(IMaterialService materials, IEnumerable<IAnnotationOverlayProvider> providers)
{
    private readonly Dictionary<string, IAnnotationOverlayProvider> overlays = providers.ToDictionary(p => p.Task);

    public byte[] Render(string folder, string relativeStem) => Render(folder, relativeStem, out _);

    public byte[] Render(string folder, string relativeStem, out bool hasAnnotations)
    {
        var source = materials.ReadDescription(folder);
        if (!overlays.TryGetValue(source.Description.Task, out var overlay))
            throw new NotSupportedException($"No overlay provider registered for {source.Description.Task}.");
        var pair = materials.ReadPairs(source.Folder).SingleOrDefault(p => p.RelativeStem == relativeStem)
            ?? throw new FileNotFoundException($"Unknown material stem '{relativeStem}'.");
        var geometry = overlay.Read(pair.ImagePath, pair.LabelPath, source.Description.Classes, source.Description.Attributes);
        hasAnnotations = geometry.Polygons.Any(p => p.Points.Count != 0);
        using var codec = SKCodec.Create(pair.ImagePath) ?? throw new InvalidDataException("Unsupported image.");
        float scale = Math.Min(1f, 1024f / Math.Max(codec.Info.Width, codec.Info.Height));
        var size = codec.GetScaledDimensions(scale);
        if ((long)size.Width * size.Height > 64_000_000)
            throw new InvalidDataException("Image exceeds the preview decoder's size limit.");
        using var decoded = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height))
            ?? throw new InvalidDataException("Could not decode the image.");
        int width = Math.Max(1, (int)Math.Round(codec.Info.Width * scale));
        int height = Math.Max(1, (int)Math.Round(codec.Info.Height * scale));
        using var output = new SKBitmap(width, height);
        using var canvas = new SKCanvas(output);
        using var sourceImage = SKImage.FromBitmap(decoded);
        canvas.DrawImage(sourceImage, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear));
        using var outline = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true };
        using var ink = new SKPaint { IsAntialias = true };
        using var font = new SKFont(SKTypeface.Default, 14f);
        foreach (var polygon in geometry.Polygons)
        {
            var points = polygon.Points.Select(p => new SKPoint((float)p.X * width, (float)p.Y * height)).ToArray();
            if (points.Length == 0) continue;
            using var path = new SKPath();
            path.MoveTo(points[0]);
            foreach (var point in points.Skip(1)) path.LineTo(point);
            path.Close();
            outline.Color = SKColors.Black;
            outline.StrokeWidth = 4;
            canvas.DrawPath(path, outline);
            var color = SKColor.FromHsv((polygon.ClassId * 137.5f + 75f) % 360f, 78, 100);
            outline.Color = color;
            outline.StrokeWidth = 2;
            canvas.DrawPath(path, outline);
            string label = $"{polygon.ClassId} {polygon.ClassName}";
            float length = font.MeasureText(label);
            float x = Math.Clamp(points[0].X, 0, Math.Max(0, width - length - 4));
            float y = Math.Clamp(points[0].Y, Math.Min(16, height), height);
            ink.Color = SKColors.Black;
            canvas.DrawRect(x, y - 16, length + 4, 16, ink);
            ink.Color = color;
            canvas.DrawText(label, x + 2, y - 3, SKTextAlign.Left, font, ink);
            foreach (var keypoint in polygon.Keypoints)
            {
                if (keypoint.Visibility == 0) continue;
                float px = (float)keypoint.Point.X * width, py = (float)keypoint.Point.Y * height;
                ink.Color = SKColors.Black;
                canvas.DrawCircle(px, py, 4, ink);
                if (keypoint.Visibility == 1)
                    canvas.DrawCircle(px, py, 2.5f, outline);
                else
                {
                    ink.Color = color;
                    canvas.DrawCircle(px, py, 3, ink);
                }
            }
        }
        using var image = SKImage.FromBitmap(output);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
