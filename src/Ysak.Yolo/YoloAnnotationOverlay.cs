using System.Globalization;
using Ysak.Materials;

namespace Ysak.Yolo;

public sealed class YoloDetectOverlayProvider : IAnnotationOverlayProvider
{
    public string Task => "detect";
    public AnnotationOverlay Read(string imagePath, string labelPath, IReadOnlyDictionary<int, string> classes)
        => YoloAnnotationReader.Read(imagePath, labelPath, classes, oriented: false);
}

public sealed class YoloObbOverlayProvider : IAnnotationOverlayProvider
{
    public string Task => "obb";
    public AnnotationOverlay Read(string imagePath, string labelPath, IReadOnlyDictionary<int, string> classes)
        => YoloAnnotationReader.Read(imagePath, labelPath, classes, oriented: true);
}

internal static class YoloAnnotationReader
{
    public static AnnotationOverlay Read(string imagePath, string labelPath, IReadOnlyDictionary<int, string> classes, bool oriented)
    {
        if (!File.Exists(imagePath)) throw new FileNotFoundException("Image does not exist.", imagePath);
        var polygons = new List<AnnotationPolygon>();
        int lineNumber = 0;
        foreach (var line in File.ReadLines(labelPath))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var expected = oriented ? 9 : 5;
            if (fields.Length != expected)
                throw new InvalidDataException($"{labelPath}:{lineNumber}: expected {expected} fields, found {fields.Length}.");
            if (!int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var classId)
                || !classes.TryGetValue(classId, out var className))
                throw new InvalidDataException($"{labelPath}:{lineNumber}: undeclared class ID '{fields[0]}'.");

            var coordinates = new double[fields.Length - 1];
            for (int i = 0; i < coordinates.Length; i++)
            {
                if (!double.TryParse(fields[i+1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    || !double.IsFinite(value) || value < 0 || value > 1)
                    throw new InvalidDataException($"{labelPath}:{lineNumber}: invalid normalized coordinate '{fields[i+1]}'.");
                coordinates[i] = value;
            }
            AnnotationPoint[] points;
            if (oriented)
            {
                points = [new(coordinates[0],coordinates[1]), new(coordinates[2],coordinates[3]),
                          new(coordinates[4],coordinates[5]), new(coordinates[6],coordinates[7])];
            }
            else
            {
                double left = coordinates[0] - coordinates[2] / 2;
                double right = coordinates[0] + coordinates[2] / 2;
                double top = coordinates[1] - coordinates[3] / 2;
                double bottom = coordinates[1] + coordinates[3] / 2;
                points = [new(left,top), new(right,top), new(right,bottom), new(left,bottom)];
            }
            polygons.Add(new(classId, className, points));
        }
        return new(Path.GetFullPath(imagePath), polygons);
    }
}
