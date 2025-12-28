using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using osu.Framework.Platform;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OsuManiaRenderer.Rendering;

/// <summary>
/// Custom headless game host that supports real GPU rendering to an offscreen framebuffer.
/// </summary>
public class HeadlessRenderHost : HeadlessGameHost
{
    private readonly int width;
    private readonly int height;

    public int RenderWidth => width;
    public int RenderHeight => height;

    public HeadlessRenderHost(
        string gameName,
        int width = 1920,
        int height = 1080)
        : base(gameName)
    {
        this.width = width;
        this.height = height;
    }

    /// <summary>
    /// Gets the renderer for accessing GPU resources.
    /// </summary>
    public IRenderer? GetRenderer()
    {
        // The renderer is available through the draw thread
        return Dependencies?.Get<IRenderer>();
    }
}
