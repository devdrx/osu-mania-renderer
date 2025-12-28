using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OsuManiaRenderer.Encoding;

/// <summary>
/// Extracts frames from the GPU render target and converts them to ImageSharp images.
/// </summary>
public class FrameExtractor : IDisposable
{
    private readonly int width;
    private readonly int height;
    private byte[]? pixelBuffer;
    private bool disposed;

    public int Width => width;
    public int Height => height;

    public FrameExtractor(int width, int height)
    {
        this.width = width;
        this.height = height;
        this.pixelBuffer = new byte[width * height * 4]; // RGBA
    }

    /// <summary>
    /// Creates an empty frame with the configured dimensions.
    /// </summary>
    public Image<Rgba32> CreateEmptyFrame()
    {
        return new Image<Rgba32>(width, height, new Rgba32(0, 0, 0, 255));
    }

    /// <summary>
    /// Creates a frame from raw pixel data.
    /// </summary>
    public Image<Rgba32> CreateFrameFromPixels(byte[] pixels)
    {
        if (pixels.Length != width * height * 4)
            throw new ArgumentException($"Pixel data size mismatch. Expected {width * height * 4}, got {pixels.Length}");

        var image = new Image<Rgba32>(width, height);
        
        // Copy pixel data row by row (ImageSharp expects top-to-bottom, GPU often provides bottom-to-top)
        for (int y = 0; y < height; y++)
        {
            var row = image.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y);
            int srcOffset = (height - 1 - y) * width * 4; // Flip vertically
            
            for (int x = 0; x < width; x++)
            {
                int pixelOffset = srcOffset + x * 4;
                row[x] = new Rgba32(
                    pixels[pixelOffset],     // R
                    pixels[pixelOffset + 1], // G
                    pixels[pixelOffset + 2], // B
                    pixels[pixelOffset + 3]  // A
                );
            }
        }

        return image;
    }

    /// <summary>
    /// Validates that a frame is not empty/black.
    /// </summary>
    public bool ValidateFrame(Image<Rgba32> image)
    {
        // Check a sampling of pixels to ensure the frame isn't completely black
        int sampleCount = 100;
        int nonBlackPixels = 0;
        var random = new Random(42); // Deterministic seed

        for (int i = 0; i < sampleCount; i++)
        {
            int x = random.Next(image.Width);
            int y = random.Next(image.Height);
            var pixel = image[x, y];
            
            // Consider a pixel non-black if any channel has significant value
            if (pixel.R > 10 || pixel.G > 10 || pixel.B > 10)
                nonBlackPixels++;
        }

        // At least 5% of sampled pixels should be non-black
        return nonBlackPixels >= sampleCount * 0.05;
    }

    /// <summary>
    /// Gets the raw pixel bytes from an image for FFmpeg piping.
    /// </summary>
    public byte[] GetRawPixelBytes(Image<Rgba32> image)
    {
        var bytes = new byte[image.Width * image.Height * 4];
        
        for (int y = 0; y < image.Height; y++)
        {
            var row = image.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y);
            int offset = y * image.Width * 4;
            
            for (int x = 0; x < image.Width; x++)
            {
                var pixel = row[x];
                int pixelOffset = offset + x * 4;
                bytes[pixelOffset] = pixel.R;
                bytes[pixelOffset + 1] = pixel.G;
                bytes[pixelOffset + 2] = pixel.B;
                bytes[pixelOffset + 3] = pixel.A;
            }
        }

        return bytes;
    }

    public void Dispose()
    {
        if (!disposed)
        {
            pixelBuffer = null;
            disposed = true;
        }
    }
}
