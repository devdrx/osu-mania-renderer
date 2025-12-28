using System.CommandLine;
using System.Diagnostics;
using osu.Game.Beatmaps;
using OsuManiaRenderer.Encoding;
using OsuManiaRenderer.Mania;
using OsuManiaRenderer.Rendering;

namespace OsuManiaRenderer;

/// <summary>
/// osu!mania Replay Renderer - Renders osu!mania replays to video with full gameplay UI.
/// </summary>
public class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Define CLI options
        var replayOption = new Option<FileInfo>(
            aliases: new[] { "--replay", "-r" },
            description: "Path to the .osr replay file")
        { IsRequired = true };

        var beatmapOption = new Option<FileInfo>(
            aliases: new[] { "--beatmap", "-b" },
            description: "Path to the .osu beatmap file")
        { IsRequired = true };

        var outputOption = new Option<FileInfo>(
            aliases: new[] { "--output", "-o" },
            description: "Output video file path",
            getDefaultValue: () => new FileInfo("output.mp4"));

        var skinOption = new Option<DirectoryInfo?>(
            aliases: new[] { "--skin", "-s" },
            description: "Path to the osu! skin directory for custom textures");

        var widthOption = new Option<int>(
            aliases: new[] { "--width", "-W" },
            description: "Output video width",
            getDefaultValue: () => 1920);

        var heightOption = new Option<int>(
            aliases: new[] { "--height", "-H" },
            description: "Output video height",
            getDefaultValue: () => 1080);

        var fpsOption = new Option<int>(
            aliases: new[] { "--fps", "-f" },
            description: "Output video FPS",
            getDefaultValue: () => 60);

        var presetOption = new Option<string>(
            aliases: new[] { "--preset", "-p" },
            description: "FFmpeg encoding preset (ultrafast, fast, medium, slow)",
            getDefaultValue: () => "medium");

        var scrollSpeedOption = new Option<double>(
            aliases: new[] { "--scroll-speed", "-S" },
            description: "Scroll speed (1-40, higher = faster falling notes)",
            getDefaultValue: () => 20.0);

        var gpuOption = new Option<bool>(
            aliases: new[] { "--gpu", "-G" },
            description: "Use GPU hardware encoding (NVENC/QSV/AMF) for faster rendering",
            getDefaultValue: () => false);

        var threadsOption = new Option<int>(
            aliases: new[] { "--threads", "-t" },
            description: "Number of parallel render threads (1-16)",
            getDefaultValue: () => 4);

        var rootCommand = new RootCommand("osu!mania Replay Renderer - Renders replays to video with full gameplay UI")
        {
            replayOption,
            beatmapOption,
            outputOption,
            skinOption,
            widthOption,
            heightOption,
            fpsOption,
            presetOption,
            scrollSpeedOption,
            gpuOption,
            threadsOption
        };

        rootCommand.SetHandler(async (context) =>
        {
            var replay = context.ParseResult.GetValueForOption(replayOption)!;
            var beatmap = context.ParseResult.GetValueForOption(beatmapOption)!;
            var output = context.ParseResult.GetValueForOption(outputOption)!;
            var skin = context.ParseResult.GetValueForOption(skinOption);
            var width = context.ParseResult.GetValueForOption(widthOption);
            var height = context.ParseResult.GetValueForOption(heightOption);
            var fps = context.ParseResult.GetValueForOption(fpsOption);
            var preset = context.ParseResult.GetValueForOption(presetOption)!;
            var scrollSpeed = context.ParseResult.GetValueForOption(scrollSpeedOption);
            var useGpu = context.ParseResult.GetValueForOption(gpuOption);
            var threads = context.ParseResult.GetValueForOption(threadsOption);

            var exitCode = await RunRenderer(
                replay.FullName,
                beatmap.FullName,
                output.FullName,
                skin?.FullName,
                width,
                height,
                fps,
                preset,
                scrollSpeed,
                useGpu,
                threads);

            context.ExitCode = exitCode;
        });

        return await rootCommand.InvokeAsync(args);
    }

    private static async Task<int> RunRenderer(
        string replayPath,
        string beatmapPath,
        string outputPath,
        string? skinPath,
        int width,
        int height,
        int fps,
        string preset,
        double scrollSpeed,
        bool useGpu = false,
        int threads = 4)
    {
        Console.WriteLine("═══════════════════════════════════════════════════════════");
        Console.WriteLine("       osu!mania Replay Renderer v4.0.0 (GPU Accelerated)");
        Console.WriteLine("═══════════════════════════════════════════════════════════");
        Console.WriteLine();

        // Clamp threads
        threads = Math.Clamp(threads, 1, 16);

        // Validate inputs
        if (!File.Exists(replayPath))
        {
            Console.Error.WriteLine($"Error: Replay file not found: {replayPath}");
            return 1;
        }

        if (!File.Exists(beatmapPath))
        {
            Console.Error.WriteLine($"Error: Beatmap file not found: {beatmapPath}");
            return 1;
        }

        // Check FFmpeg availability
        if (!FFmpegEncoder.IsFFmpegAvailable())
        {
            Console.Error.WriteLine("Error: FFmpeg not found in PATH. Please install FFmpeg.");
            return 1;
        }

        // Validate skin path
        if (!string.IsNullOrEmpty(skinPath))
        {
            if (!Directory.Exists(skinPath))
            {
                Console.WriteLine($"  Warning: Skin path not found: {skinPath}");
                skinPath = null;
            }
            else
            {
                Console.WriteLine($"  Skin:         {Path.GetFileName(skinPath)}");
            }
        }

        Console.WriteLine($"  Replay:       {Path.GetFileName(replayPath)}");
        Console.WriteLine($"  Beatmap:      {Path.GetFileName(beatmapPath)}");
        Console.WriteLine($"  Output:       {outputPath}");
        Console.WriteLine($"  Resolution:   {width}x{height} @ {fps} FPS");
        Console.WriteLine($"  Scroll Speed: {scrollSpeed:F0}");
        Console.WriteLine($"  Preset:       {preset}");
        Console.WriteLine($"  GPU Encoding: {(useGpu ? "Enabled (auto-detect)" : "Disabled")}");
        Console.WriteLine();

        try
        {
            // Load replay and beatmap
            Console.Write("Loading beatmap and replay... ");
            var loader = new ReplayBeatmapLoader(beatmapPath, replayPath, skinPath);
            var beatmap = loader.LoadBeatmap();
            var replay = loader.LoadReplay();
            Console.WriteLine("Done");

            // Validate it's a mania replay
            if (replay.RulesetId != 3)
            {
                Console.Error.WriteLine($"Error: This tool only supports osu!mania replays. Got ruleset ID: {replay.RulesetId}");
                return 1;
            }

            // Parse replay frames
            var replayFrames = replay.ParseFrames();

            Console.WriteLine($"  Beatmap:      {beatmap.Metadata.Title} [{beatmap.BeatmapInfo.DifficultyName}]");
            Console.WriteLine($"  Player:       {replay.PlayerName}");
            Console.WriteLine($"  Score:        {replay.TotalScore:N0}");
            Console.WriteLine($"  Combo:        {replay.MaxCombo}x");
            Console.WriteLine($"  Keys:         {(int)beatmap.BeatmapInfo.Difficulty.CircleSize}K");
            Console.WriteLine($"  Frames:       {replayFrames.Count} replay frames");
            Console.WriteLine();

            // Get audio path
            var audioPath = loader.GetAudioPath();
            if (!string.IsNullOrEmpty(audioPath))
            {
                Console.WriteLine($"  Audio:        {Path.GetFileName(audioPath)}");
            }

            // Calculate timing
            var duration = loader.GetBeatmapDuration();
            var startTime = Math.Max(0, (beatmap.HitObjects.FirstOrDefault()?.StartTime ?? 0) - 2000);
            var endTime = duration + 3000;
            
            // Add time for results screen (5 seconds at 30fps = 150 frames)
            var resultsDuration = 5000.0; // 5 seconds
            var totalGameplayFrames = (int)Math.Ceiling((endTime - startTime) / (1000.0 / fps));
            var resultsFrames = (int)(resultsDuration / (1000.0 / fps));
            var totalFrames = totalGameplayFrames + resultsFrames;

            Console.WriteLine($"  Duration:     {TimeSpan.FromMilliseconds(endTime - startTime):mm\\:ss\\.fff} + 5s results");
            Console.WriteLine($"  Total:        {totalFrames:N0} video frames");
            Console.WriteLine();

            // Initialize renderer
            Console.WriteLine("Initializing gameplay renderer...");
            using var renderer = new ManiaGameplayRenderer(
                width, height,
                beatmap,
                replayFrames,
                replay,  // Pass actual replay stats
                skinPath,
                scrollSpeed);

            // Set up FFmpeg encoder with audio and GPU encoding
            using var encoder = new FFmpegEncoder(outputPath, width, height, fps, audioPath, preset, "libx264", useGpu);
            encoder.Start();

            Console.WriteLine($"Starting render... (Encoder: {encoder.GetEncoderName()})");
            Console.WriteLine();

            var stopwatch = Stopwatch.StartNew();
            var frameDuration = 1000.0 / fps;
            var lastProgressTime = DateTime.Now;
            int framesRendered = 0;

            // Determine batch size based on thread count
            int batchSize = Math.Max(4, threads * 2);
            var frameBuffer = new byte[width * height * 4];

            // Frame-by-frame rendering with parallel pixel conversion
            Console.WriteLine($"  Rendering {totalGameplayFrames:N0} gameplay frames...");
            
            for (int frameIndex = 0; frameIndex < totalGameplayFrames; frameIndex++)
            {
                var currentTime = startTime + frameIndex * frameDuration;

                // Render frame
                using var frame = renderer.RenderFrame(currentTime, duration);
                
                // Parallel pixel extraction to byte array
                Parallel.For(0, height, y =>
                {
                    var row = frame.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y);
                    int offset = y * width * 4;
                    for (int x = 0; x < width; x++)
                    {
                        var pixel = row[x];
                        int px = offset + x * 4;
                        frameBuffer[px] = pixel.R;
                        frameBuffer[px + 1] = pixel.G;
                        frameBuffer[px + 2] = pixel.B;
                        frameBuffer[px + 3] = pixel.A;
                    }
                });

                encoder.WriteRawFrame(frameBuffer);
                framesRendered++;

                // Progress reporting with FPS
                if ((DateTime.Now - lastProgressTime).TotalMilliseconds >= 500)
                {
                    var progress = (double)frameIndex / totalFrames * 100;
                    var elapsed = stopwatch.Elapsed;
                    var currentFps = framesRendered / elapsed.TotalSeconds;
                    var eta = progress > 0 
                        ? TimeSpan.FromTicks((long)(elapsed.Ticks * (100 - progress) / progress))
                        : TimeSpan.Zero;
                    
                    Console.Write($"\r  Progress: {progress:F1}% | Frame {frameIndex + 1:N0}/{totalFrames:N0} | {currentFps:F1} fps | ETA: {eta:mm\\:ss}   ");
                    lastProgressTime = DateTime.Now;
                }
            }

            // Render results screen
            Console.Write("\r  Rendering results screen...                                                        ");
            using var resultsFrame = renderer.RenderResultsScreen();
            
            // Convert results frame to bytes once
            Parallel.For(0, height, y =>
            {
                var row = resultsFrame.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y);
                int offset = y * width * 4;
                for (int x = 0; x < width; x++)
                {
                    var pixel = row[x];
                    int px = offset + x * 4;
                    frameBuffer[px] = pixel.R;
                    frameBuffer[px + 1] = pixel.G;
                    frameBuffer[px + 2] = pixel.B;
                    frameBuffer[px + 3] = pixel.A;
                }
            });

            // Write results screen frames (same frame repeated)
            for (int i = 0; i < resultsFrames; i++)
            {
                encoder.WriteRawFrame(frameBuffer);
            }

            Console.WriteLine();
            Console.WriteLine();
            Console.WriteLine("Finalizing video...");
            encoder.Finish();

            stopwatch.Stop();
            var avgFps = encoder.FrameCount / stopwatch.Elapsed.TotalSeconds;
            Console.WriteLine();
            Console.WriteLine("═══════════════════════════════════════════════════════════");
            Console.WriteLine($"  Render complete!");
            Console.WriteLine($"  Output:  {outputPath}");
            Console.WriteLine($"  Frames:  {encoder.FrameCount:N0}");
            Console.WriteLine($"  Time:    {stopwatch.Elapsed:mm\\:ss\\.fff}");
            Console.WriteLine($"  Avg FPS: {avgFps:F1}");
            if (!string.IsNullOrEmpty(audioPath))
                Console.WriteLine($"  Audio:   Included from beatmap");
            Console.WriteLine("═══════════════════════════════════════════════════════════");

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine($"Error: {ex.Message}");
            Console.Error.WriteLine();
            Console.Error.WriteLine("Stack trace:");
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }
}
