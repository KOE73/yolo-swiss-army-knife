namespace Ysak.Materials;

/// <summary>All points are normalized to the original image's width and height.</summary>
public readonly record struct AnnotationPoint(double X, double Y);

/// <summary>Visibility is absent for XY labels, or 0 (unlabeled), 1 (occluded), 2 (visible).</summary>
public readonly record struct AnnotationKeypoint(AnnotationPoint Point, int? Visibility);

public sealed record AnnotationPolygon(int ClassId, string ClassName, IReadOnlyList<AnnotationPoint> Points)
{
    public IReadOnlyList<AnnotationKeypoint> Keypoints { get; init; } = [];
}
public sealed record AnnotationOverlay(string ImagePath, IReadOnlyList<AnnotationPolygon> Polygons);

public interface IAnnotationOverlayProvider
{
    string Task { get; }
    AnnotationOverlay Read(string imagePath, string labelPath, IReadOnlyDictionary<int, string> classes,
        IReadOnlyDictionary<string, string>? attributes = null);
}
