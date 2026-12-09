using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ysak.Materials;

namespace Ysak.Yolo;

public static class YoloOverlayRegistration
{
    public static IServiceCollection AddYoloAnnotationOverlays(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAnnotationOverlayProvider, YoloDetectOverlayProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAnnotationOverlayProvider, YoloObbOverlayProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAnnotationOverlayProvider, YoloSegmentOverlayProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAnnotationOverlayProvider, YoloPoseOverlayProvider>());
        return services;
    }
}

public sealed class YoloDetectOverlayProvider() : YoloAnnotationOverlayProvider("detect") { }
public sealed class YoloObbOverlayProvider() : YoloAnnotationOverlayProvider("obb") { }
public sealed class YoloSegmentOverlayProvider() : YoloAnnotationOverlayProvider("segment") { }
public sealed class YoloPoseOverlayProvider() : YoloAnnotationOverlayProvider("pose") { }

public abstract class YoloAnnotationOverlayProvider(string task) : IAnnotationOverlayProvider
{
    public string Task => task;

    public AnnotationOverlay Read(string imagePath, string labelPath, IReadOnlyDictionary<int, string> classes,
        IReadOnlyDictionary<string, string>? attributes = null)
    {
        if (!File.Exists(imagePath)) throw new FileNotFoundException("Image does not exist.", imagePath);
        var (keypointCount, dimensions) = task == "pose" ? ReadPoseShape(attributes) : (0, 0);
        var polygons = new List<AnnotationPolygon>();
        int lineNumber = 0;
        foreach (var line in File.ReadLines(labelPath))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            bool valid = task switch
            {
                "detect" => fields.Length == 5,
                "obb" => fields.Length == 9,
                "segment" => fields.Length >= 7 && fields.Length % 2 == 1,
                "pose" => fields.Length == 5L + (long)keypointCount * dimensions,
                _ => false
            };
            if (!valid) throw new InvalidDataException($"{labelPath}:{lineNumber}: invalid {task} field count ({fields.Length}).");
            if (!int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int id)
                || !classes.TryGetValue(id, out var name))
                throw new InvalidDataException($"{labelPath}:{lineNumber}: undeclared class ID '{fields[0]}'.");

            double Number(int i, bool visibility = false)
            {
                if (!double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    || !double.IsFinite(value) || (visibility ? value is not (0 or 1 or 2) : value is < 0 or > 1))
                    throw new InvalidDataException($"{labelPath}:{lineNumber}: invalid {(visibility ? "visibility" : "coordinate")} '{fields[i]}'.");
                return value;
            }

            if (task is "segment" or "obb")
            {
                var points = new AnnotationPoint[(fields.Length - 1) / 2];
                for (int i = 0; i < points.Length; i++)
                    points[i] = new(Number(1 + 2 * i), Number(2 + 2 * i));
                polygons.Add(new(id, name, points));
                continue;
            }
            double cx = Number(1), cy = Number(2), halfWidth = Number(3) / 2, halfHeight = Number(4) / 2;
            AnnotationPoint[] box = [new(cx - halfWidth, cy - halfHeight), new(cx + halfWidth, cy - halfHeight),
                new(cx + halfWidth, cy + halfHeight), new(cx - halfWidth, cy + halfHeight)];
            var keypoints = new AnnotationKeypoint[keypointCount];
            for (int i = 0; i < keypointCount; i++)
            {
                int start = 5 + i * dimensions;
                keypoints[i] = new(new(Number(start), Number(start + 1)),
                    dimensions == 3 ? (int)Number(start + 2, visibility: true) : null);
            }
            polygons.Add(new(id, name, box) { Keypoints = keypoints });
        }
        return new(Path.GetFullPath(imagePath), polygons);
    }

    private static (int Count, int Dimensions) ReadPoseShape(IReadOnlyDictionary<string, string>? attributes)
    {
        const string hint = "Pose preview requires attributes.kpt_shape as a string such as \"[17, 3]\" (count, 2 or 3 dimensions).";
        if (attributes == null || !attributes.TryGetValue("kpt_shape", out var raw) || string.IsNullOrWhiteSpace(raw))
            throw new InvalidDataException(hint);
        try
        {
            var shape = JsonSerializer.Deserialize<int[]>(raw);
            if (shape is not [> 0, 2 or 3]) throw new InvalidDataException(hint);
            return (shape[0], shape[1]);
        }
        catch (JsonException ex) { throw new InvalidDataException(hint, ex); }
    }
}
