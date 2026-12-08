namespace Ysak.Web;

internal static class BrandAssets
{
    public static IResult Favicon() => Results.Stream(
        typeof(BrandAssets).Assembly.GetManifestResourceStream("Ysak.Web.ysak.ico")
            ?? throw new InvalidOperationException("Missing embedded YSAK icon."),
        contentType: "image/x-icon");
}
