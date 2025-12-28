using OsuManiaRenderer.Rendering;

namespace OsuManiaRenderer.Mania;

/// <summary>
/// Tracks gameplay state: score, combo, accuracy, HP, and judgments.
/// </summary>
public class GameplayStateTracker
{
    private readonly List<HitObjectTiming> hitObjects = new();
    private readonly List<ReplayFrame> replayFrames;
    private readonly double overallDifficulty;
    
    // Timing windows (in ms) based on OD
    private readonly double marvelousWindow;
    private readonly double perfectWindow;
    private readonly double greatWindow;
    private readonly double goodWindow;
    private readonly double badWindow;

    // Current state
    public long CurrentScore { get; private set; }
    public int CurrentCombo { get; private set; }
    public int MaxCombo { get; private set; }
    public double CurrentAccuracy { get; private set; } = 100.0;
    public double CurrentHP { get; private set; } = 100.0;
    public Judgment LastJudgment { get; private set; } = Judgment.None;
    public double LastJudgmentTime { get; private set; }
    public double LastHitError { get; private set; }

    // Judgment counts
    public int MarvelousCount { get; private set; }
    public int PerfectCount { get; private set; }
    public int GreatCount { get; private set; }
    public int GoodCount { get; private set; }
    public int BadCount { get; private set; }
    public int MissCount { get; private set; }

    // Key press tracking
    private readonly int[] keyPressCounts;
    private readonly bool[] previousKeyStates;

    public int KeyCount { get; }

    public GameplayStateTracker(
        IEnumerable<osu.Game.Rulesets.Objects.HitObject> beatmapHitObjects,
        List<ReplayFrame> replayFrames,
        double overallDifficulty,
        int keyCount)
    {
        this.replayFrames = replayFrames;
        this.overallDifficulty = overallDifficulty;
        this.KeyCount = keyCount;
        this.keyPressCounts = new int[keyCount];
        this.previousKeyStates = new bool[keyCount];

        // Calculate timing windows based on OD
        // osu!mania timing: base ± (3 - 0.33 * OD) * rate_adjustment
        marvelousWindow = 16;
        perfectWindow = 64 - 3 * overallDifficulty;
        greatWindow = 97 - 3 * overallDifficulty;
        goodWindow = 127 - 3 * overallDifficulty;
        badWindow = 151 - 3 * overallDifficulty;

        // Build hit object list with column info
        foreach (var ho in beatmapHitObjects)
        {
            var xProp = ho.GetType().GetProperty("X");
            float x = xProp?.GetValue(ho) is float xVal ? xVal : 0;
            int column = (int)Math.Floor(x * keyCount / 512.0);
            
            var endTimeProp = ho.GetType().GetProperty("EndTime");
            double endTime = endTimeProp?.GetValue(ho) is double et ? et : ho.StartTime;
            
            hitObjects.Add(new HitObjectTiming
            {
                StartTime = ho.StartTime,
                EndTime = endTime,
                Column = column,
                IsLongNote = endTime > ho.StartTime,
                WasHit = false
            });
        }
    }

    /// <summary>
    /// Updates gameplay state for the current time.
    /// </summary>
    public void Update(double currentTime)
    {
        // Get current key states from replay
        var keyStates = GetKeyStatesAtTime(currentTime);
        
        // Track key press counts
        for (int i = 0; i < KeyCount; i++)
        {
            bool isPressed = (keyStates & (1 << i)) != 0;
            if (isPressed && !previousKeyStates[i])
            {
                keyPressCounts[i]++;
            }
            previousKeyStates[i] = isPressed;
        }

        // Process upcoming hit objects
        foreach (var ho in hitObjects.Where(h => !h.WasHit && h.StartTime <= currentTime + 200))
        {
            if (ho.StartTime <= currentTime)
            {
                // Check if key was pressed at the right time
                var hitFrame = FindHitFrame(ho.Column, ho.StartTime);
                
                if (hitFrame != null)
                {
                    var error = hitFrame.Time - ho.StartTime;
                    ProcessHit(ho, error, currentTime);
                }
                else if (currentTime > ho.StartTime + badWindow)
                {
                    // Missed
                    ProcessMiss(ho, currentTime);
                }
            }
        }

        // Update accuracy
        UpdateAccuracy();
    }

    private ReplayFrame? FindHitFrame(int column, double targetTime)
    {
        // Find the replay frame where the column was pressed closest to the target time
        ReplayFrame? bestFrame = null;
        double bestError = double.MaxValue;
        bool wasPressed = false;

        foreach (var frame in replayFrames.Where(f => Math.Abs(f.Time - targetTime) < badWindow * 2))
        {
            bool isPressed = frame.IsColumnPressed(column);
            
            // Detect key-down event
            if (isPressed && !wasPressed)
            {
                var error = Math.Abs(frame.Time - targetTime);
                if (error < bestError)
                {
                    bestError = error;
                    bestFrame = frame;
                }
            }
            wasPressed = isPressed;
        }

        return bestFrame;
    }

    private void ProcessHit(HitObjectTiming ho, double error, double currentTime)
    {
        ho.WasHit = true;
        LastHitError = error;
        LastJudgmentTime = currentTime;
        
        var absError = Math.Abs(error);
        Judgment judgment;
        int scoreValue;

        if (absError <= marvelousWindow)
        {
            judgment = Judgment.Marvelous;
            scoreValue = 320;
            MarvelousCount++;
        }
        else if (absError <= perfectWindow)
        {
            judgment = Judgment.Perfect;
            scoreValue = 300;
            PerfectCount++;
        }
        else if (absError <= greatWindow)
        {
            judgment = Judgment.Great;
            scoreValue = 200;
            GreatCount++;
        }
        else if (absError <= goodWindow)
        {
            judgment = Judgment.Good;
            scoreValue = 100;
            GoodCount++;
        }
        else if (absError <= badWindow)
        {
            judgment = Judgment.Bad;
            scoreValue = 50;
            BadCount++;
        }
        else
        {
            ProcessMiss(ho, currentTime);
            return;
        }

        LastJudgment = judgment;
        CurrentCombo++;
        MaxCombo = Math.Max(MaxCombo, CurrentCombo);
        
        // Score calculation (simplified osu!mania scoring)
        CurrentScore += scoreValue * (1 + CurrentCombo / 10);
        
        // HP gain
        CurrentHP = Math.Min(100, CurrentHP + 2);
    }

    private void ProcessMiss(HitObjectTiming ho, double currentTime)
    {
        ho.WasHit = true;
        LastJudgment = Judgment.Miss;
        LastJudgmentTime = currentTime;
        MissCount++;
        CurrentCombo = 0;
        
        // HP loss
        CurrentHP = Math.Max(0, CurrentHP - 5);
    }

    private void UpdateAccuracy()
    {
        var totalHits = MarvelousCount + PerfectCount + GreatCount + GoodCount + BadCount + MissCount;
        if (totalHits == 0)
        {
            CurrentAccuracy = 100.0;
            return;
        }

        // osu!mania accuracy calculation
        var totalScore = MarvelousCount * 300 + PerfectCount * 300 + GreatCount * 200 
                       + GoodCount * 100 + BadCount * 50;
        var maxScore = totalHits * 300;
        CurrentAccuracy = (double)totalScore / maxScore * 100;
    }

    private int GetKeyStatesAtTime(double time)
    {
        if (replayFrames.Count == 0)
            return 0;
            
        // Binary search for the nearest frame
        int left = 0, right = replayFrames.Count - 1;
        while (left < right)
        {
            int mid = (left + right + 1) / 2;
            if (replayFrames[mid].Time <= time)
                left = mid;
            else
                right = mid - 1;
        }
        
        return replayFrames[left].ColumnStates;
    }

    /// <summary>
    /// Gets the key press count for a column.
    /// </summary>
    public int GetKeyPressCount(int column)
    {
        return column >= 0 && column < keyPressCounts.Length ? keyPressCounts[column] : 0;
    }

    /// <summary>
    /// Gets whether a key is currently pressed.
    /// </summary>
    public bool IsKeyPressed(int column, double currentTime)
    {
        var states = GetKeyStatesAtTime(currentTime);
        return (states & (1 << column)) != 0;
    }

    /// <summary>
    /// Gets time since last judgment for animation purposes.
    /// </summary>
    public double GetJudgmentAge(double currentTime)
    {
        return currentTime - LastJudgmentTime;
    }

    private class HitObjectTiming
    {
        public double StartTime { get; set; }
        public double EndTime { get; set; }
        public int Column { get; set; }
        public bool IsLongNote { get; set; }
        public bool WasHit { get; set; }
    }
}
