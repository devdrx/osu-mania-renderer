using System.Collections.Concurrent;
using System.Diagnostics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OsuManiaRenderer.Encoding;

/// <summary>
/// Encodes frames to video using FFmpeg via process piping.
/// Supports GPU encoding (NVENC) and parallel frame writing.
/// </summary>
public class FFmpegEncoder : IDisposable
{
    private readonly string outputPath;
    private readonly int width;
    private readonly int height;
    private readonly int fps;
    private readonly string? audioPath;
    private readonly string preset;
    private readonly string encoder;
    private readonly bool useHardwareEncoding;
    
    private Process? ffmpegProcess;
    private Stream? stdin;
    private bool disposed;
    private int frameCount;
    private readonly object writeLock = new();

    // Pre-allocated buffer for better performance
    private readonly byte[] frameBuffer;

    public int FrameCount => frameCount;
    public bool IsRunning => ffmpegProcess != null && !ffmpegProcess.HasExited;

    public FFmpegEncoder(
        string outputPath,
        int width,
        int height,
        int fps = 60,
        string? audioPath = null,
        string preset = "medium",
        string encoder = "libx264",
        bool useHardwareEncoding = false)
    {
        this.outputPath = outputPath;
        this.width = width;
        this.height = height;
        this.fps = fps;
        this.audioPath = audioPath;
        this.preset = preset;
        this.useHardwareEncoding = useHardwareEncoding;
        
        // Auto-detect GPU encoder if hardware encoding requested
        if (useHardwareEncoding)
        {
            this.encoder = DetectHardwareEncoder() ?? encoder;
        }
        else
        {
            this.encoder = encoder;
        }

        // Pre-allocate frame buffer
        frameBuffer = new byte[width * height * 4];
    }

    /// <summary>
    /// Detects available hardware encoder (NVENC, QSV, or AMF).
    /// </summary>
    private static string? DetectHardwareEncoder()
    {
        // Try NVENC (NVIDIA)
        if (IsEncoderAvailable("h264_nvenc"))
            return "h264_nvenc";
        
        // Try Quick Sync (Intel)
        if (IsEncoderAvailable("h264_qsv"))
            return "h264_qsv";
        
        // Try AMF (AMD)
        if (IsEncoderAvailable("h264_amf"))
            return "h264_amf";
        
        return null;
    }

    private static bool IsEncoderAvailable(string encoderName)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-hide_banner -encoders",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            process.Start();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            return output.Contains(encoderName);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Checks if FFmpeg is available in the system PATH.
    /// </summary>
    public static bool IsFFmpegAvailable()
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = "-version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            process.Start();
            process.WaitForExit(5000);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Starts the FFmpeg process and prepares for frame input.
    /// </summary>
    public void Start()
    {
        if (ffmpegProcess != null)
            throw new InvalidOperationException("Encoder already started");

        var arguments = BuildFFmpegArguments();
        
        ffmpegProcess = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };

        ffmpegProcess.ErrorDataReceived += (sender, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
            {
                Console.Error.WriteLine($"[FFmpeg] {e.Data}");
            }
        };

        ffmpegProcess.Start();
        ffmpegProcess.BeginErrorReadLine();
        
        stdin = ffmpegProcess.StandardInput.BaseStream;
        frameCount = 0;
    }

    /// <summary>
    /// Writes a frame to the FFmpeg input stream (thread-safe).
    /// </summary>
    public void WriteFrame(Image<Rgba32> frame)
    {
        if (stdin == null)
            throw new InvalidOperationException("Encoder not started");

        if (frame.Width != width || frame.Height != height)
            throw new ArgumentException($"Frame size mismatch. Expected {width}x{height}, got {frame.Width}x{frame.Height}");

        // Convert frame to raw RGBA bytes
        var bytes = new byte[width * height * 4];
        
        for (int y = 0; y < height; y++)
        {
            var row = frame.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y);
            int offset = y * width * 4;
            
            for (int x = 0; x < width; x++)
            {
                var pixel = row[x];
                int pixelOffset = offset + x * 4;
                bytes[pixelOffset] = pixel.R;
                bytes[pixelOffset + 1] = pixel.G;
                bytes[pixelOffset + 2] = pixel.B;
                bytes[pixelOffset + 3] = pixel.A;
            }
        }

        // Thread-safe write
        lock (writeLock)
        {
            stdin.Write(bytes, 0, bytes.Length);
            frameCount++;
        }
    }

    /// <summary>
    /// Writes raw pixel bytes directly to FFmpeg (thread-safe).
    /// </summary>
    public void WriteRawFrame(byte[] pixelData)
    {
        if (stdin == null)
            throw new InvalidOperationException("Encoder not started");

        if (pixelData.Length != width * height * 4)
            throw new ArgumentException($"Pixel data size mismatch. Expected {width * height * 4}, got {pixelData.Length}");

        lock (writeLock)
        {
            stdin.Write(pixelData, 0, pixelData.Length);
            frameCount++;
        }
    }

    /// <summary>
    /// Finishes encoding and closes the FFmpeg process.
    /// </summary>
    public void Finish()
    {
        if (stdin != null)
        {
            stdin.Close();
            stdin = null;
        }

        if (ffmpegProcess != null)
        {
            ffmpegProcess.WaitForExit(60000);
            
            if (!ffmpegProcess.HasExited)
            {
                ffmpegProcess.Kill();
            }
        }
    }

    private string BuildFFmpegArguments()
    {
        var args = new List<string>
        {
            "-y",
            "-f", "rawvideo",
            "-pix_fmt", "rgba",
            "-s", $"{width}x{height}",
            "-r", fps.ToString(),
            "-i", "-"
        };

        // Add audio input if provided
        if (!string.IsNullOrEmpty(audioPath) && File.Exists(audioPath))
        {
            args.AddRange(new[] { "-i", $"\"{audioPath}\"" });
            args.AddRange(new[] { "-c:a", "aac", "-b:a", "192k" });
        }

        // Video encoding settings
        args.AddRange(new[] { "-c:v", encoder });

        // Hardware encoder specific settings
        if (encoder == "h264_nvenc")
        {
            args.AddRange(new[]
            {
                "-preset", preset == "ultrafast" ? "p1" : preset == "fast" ? "p4" : "p5",
                "-rc", "vbr",
                "-cq", "18",
                "-b:v", "0"
            });
        }
        else if (encoder == "h264_qsv")
        {
            args.AddRange(new[]
            {
                "-preset", preset == "ultrafast" ? "veryfast" : preset,
                "-global_quality", "18"
            });
        }
        else if (encoder == "h264_amf")
        {
            args.AddRange(new[]
            {
                "-quality", "speed",
                "-rc", "vbr_latency",
                "-qp_i", "18",
                "-qp_p", "18"
            });
        }
        else
        {
            // libx264 software encoding
            args.AddRange(new[]
            {
                "-preset", preset,
                "-crf", "18"
            });
        }

        args.AddRange(new[]
        {
            "-pix_fmt", "yuv420p",
            "-movflags", "+faststart"
        });

        // Map streams if audio is present
        if (!string.IsNullOrEmpty(audioPath) && File.Exists(audioPath))
        {
            args.AddRange(new[] { "-map", "0:v", "-map", "1:a?" });
        }

        args.Add($"\"{outputPath}\"");

        return string.Join(" ", args);
    }

    public string GetEncoderName() => encoder;

    public void Dispose()
    {
        if (!disposed)
        {
            Finish();
            ffmpegProcess?.Dispose();
            disposed = true;
        }
    }
}
