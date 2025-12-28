using osu.Framework.Timing;

namespace OsuManiaRenderer.Rendering;

/// <summary>
/// A deterministic clock that allows manual frame-by-frame time advancement.
/// This ensures reproducible rendering output regardless of system performance.
/// </summary>
public class DeterministicFrameClock : IFrameBasedClock, IAdjustableClock
{
    private double currentTime;
    private double lastFrameTime;
    private double elapsedFrameTime;
    private double rate = 1.0;
    private bool isRunning = true;

    public double CurrentTime => currentTime;
    public double Rate
    {
        get => rate;
        set => rate = value;
    }
    public bool IsRunning => isRunning;

    public double ElapsedFrameTime => elapsedFrameTime;
    public double FramesPerSecond => 60; // Nominal value
    public FrameTimeInfo TimeInfo => new FrameTimeInfo
    {
        Elapsed = elapsedFrameTime,
        Current = currentTime
    };

    /// <summary>
    /// Sets the current time to an absolute value.
    /// </summary>
    public void SetTime(double time)
    {
        lastFrameTime = currentTime;
        currentTime = time;
        elapsedFrameTime = currentTime - lastFrameTime;
    }

    /// <summary>
    /// Advances the clock by the specified number of milliseconds.
    /// </summary>
    public void AdvanceFrame(double milliseconds)
    {
        SetTime(currentTime + milliseconds);
    }

    /// <summary>
    /// Resets the clock to zero.
    /// </summary>
    public void Reset()
    {
        currentTime = 0;
        lastFrameTime = 0;
        elapsedFrameTime = 0;
    }

    public void Start() => isRunning = true;
    public void Stop() => isRunning = false;

    public bool Seek(double position)
    {
        SetTime(position);
        return true;
    }

    public void ResetSpeedAdjustments()
    {
        rate = 1.0;
    }

    public void ProcessFrame()
    {
        // No-op for manual clock - time is advanced externally
    }
}
