namespace Ysak.Materials;

/// <summary>All points are normalized to the original image's width and height.</summary>
public readonly record struct AnnotationPoint(double X, double Y);

public sealed record AnnotationPolygon(int ClassId, string ClassName, IReadOnlyList<AnnotationPoint> Points);
public sealed record AnnotationOverlay(string ImagePath, IReadOnlyList<AnnotationPolygon> Polygons);

public interface IAnnotationOverlayProvider
{
    string Task { get; }
    AnnotationOverlay Read(string imagePath, string labelPath, IReadOnlyDictionary<int, string> classes);
}
