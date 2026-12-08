using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Ysak.Preview;

namespace Ysak.Mcp;

[McpServerToolType]
public sealed class PreviewTools(MaterialPreview preview)
{
    [McpServerTool, Description("Draw the source annotation and class names on the paired image. Returns a PNG preview.")]
    public ImageContentBlock PreviewMaterial(string folder, string relativeStem)
        => ImageContentBlock.FromBytes(preview.Render(folder, relativeStem), "image/png");
}
