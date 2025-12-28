using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using OsuManiaRenderer.Rendering;

namespace OsuManiaRenderer.Mania;

/// <summary>
/// Renders osu!mania gameplay with proper osu-lazer simulation.
/// Uses accurate OD-based hit windows from the osu-lazer source code.
/// </summary>
public class ManiaGameplayRenderer : IDisposable
{
    private readonly int width;
    private readonly int height;
    private readonly int keyCount;
    private readonly double scrollSpeed;
    private readonly ManiaSkinManager skinManager;
    private readonly List<HitObjectData> hitObjects;
    private readonly List<ReplayFrame> replayFrames;
    private readonly string beatmapTitle;
    private readonly string difficultyName;
    private readonly ReplayData replayStats;
    private readonly int totalNotes;

    // OD-based hit windows using osu-lazer's DifficultyRange formula
    // DifficultyRange(min, mid, max) maps OD 0→min, OD 5→mid, OD 10→max
    private readonly double hitWindowPerfect;  // Rainbow MAX (osu!mania Perfect = 320)
    private readonly double hitWindowGreat;    // 300 (osu!mania Great)
    private readonly double hitWindowGood;     // 200 (osu!mania Good)
    private readonly double hitWindowOk;       // 100 (osu!mania Ok)
    private readonly double hitWindowMeh;      // 50  (osu!mania Meh)
    private readonly double hitWindowMiss;     // Miss window

    // Layout
    private readonly int playfieldWidth;
    private readonly int playfieldX;
    private readonly int columnWidth;
    private readonly int[] columnX;
    private readonly int receptorY;
    private readonly int noteHeight = 70;

    // Fonts
    private readonly Font scoreFont;
    private readonly Font comboFont;
    private readonly Font accuracyFont;
    private readonly Font judgmentFont;
    private readonly Font smallFont;
    private readonly Font titleFont;
    private readonly Font gradeFont;
    private readonly Font statFont;

    // Fallback colors
    private readonly Color[] columnColors;

    // Error bar tracking
    private readonly List<HitErrorEntry> hitErrors = new();

    // ===== LIVE SCORING =====
    private int currentScore;
    private int currentCombo;
    private int maxCombo;
    private double bonus = 100;

    // Hit counts using osu!mania naming
    private int countPerfect;  // 320 (rainbow MAX)
    private int countGreat;    // 300
    private int countGood;     // 200
    private int countOk;       // 100
    private int countMeh;      // 50
    private int countMiss;     // Miss

    private double currentAccuracy = 100.0;
    private Judgment lastJudgment = Judgment.None;
    private double lastJudgmentTime;
    private readonly bool[] previousKeyStates;
    private readonly bool[] currentKeyStates;

    private bool disposed;

    public ManiaGameplayRenderer(
        int width, int height,
        osu.Game.Beatmaps.Beatmap beatmap,
        List<ReplayFrame> replayFrames,
        ReplayData replayStats,
        string? skinPath,
        double scrollSpeed = 1.0)
    {
        this.width = width;
        this.height = height;
        this.scrollSpeed = scrollSpeed;
        this.replayFrames = replayFrames;
        this.replayStats = replayStats;
        this.beatmapTitle = beatmap.Metadata.Title ?? "Unknown";
        this.difficultyName = beatmap.BeatmapInfo.DifficultyName ?? "";

        keyCount = beatmap.BeatmapInfo.Difficulty.CircleSize > 0
            ? (int)beatmap.BeatmapInfo.Difficulty.CircleSize : 4;

        // Calculate OD-based hit windows using osu-lazer's DifficultyRange formula
        // DifficultyRange(OD, min, mid, max) - piecewise linear: OD0→min, OD5→mid, OD10→max
        double od = beatmap.BeatmapInfo.Difficulty.OverallDifficulty;
        
        // osu!mania hit window ranges from ManiaHitWindows.cs:
        // Perfect: DifficultyRange(22.4, 19.4, 13.9)
        // Great:   DifficultyRange(64, 49, 34)
        // Good:    DifficultyRange(97, 82, 67)
        // Ok:      DifficultyRange(127, 112, 97)
        // Meh:     DifficultyRange(151, 136, 121)
        // Miss:    DifficultyRange(188, 173, 158)
        hitWindowPerfect = CalculateDifficultyRange(od, 22.4, 19.4, 13.9);
        hitWindowGreat = CalculateDifficultyRange(od, 64, 49, 34);
        hitWindowGood = CalculateDifficultyRange(od, 97, 82, 67);
        hitWindowOk = CalculateDifficultyRange(od, 127, 112, 97);
        hitWindowMeh = CalculateDifficultyRange(od, 151, 136, 121);
        hitWindowMiss = CalculateDifficultyRange(od, 188, 173, 158);

        previousKeyStates = new bool[keyCount];
        currentKeyStates = new bool[keyCount];
        skinManager = new ManiaSkinManager(skinPath, keyCount);

        // Layout
        columnWidth = Math.Max(100, Math.Min(140, (width - 280) / keyCount));
        playfieldWidth = columnWidth * keyCount;
        playfieldX = (width - playfieldWidth) / 2;
        receptorY = height - 140;

        columnX = new int[keyCount];
        for (int i = 0; i < keyCount; i++)
            columnX[i] = playfieldX + i * columnWidth;

        columnColors = ManiaSkinManager.GetDefaultColors(keyCount);

        // Extract hit objects
        hitObjects = beatmap.HitObjects.Select(ho =>
        {
            var xProp = ho.GetType().GetProperty("X");
            float xVal = xProp?.GetValue(ho) is float v ? v : 0;
            var endTimeProp = ho.GetType().GetProperty("EndTime");
            double endTime = endTimeProp?.GetValue(ho) is double et ? et : ho.StartTime;

            return new HitObjectData
            {
                StartTime = ho.StartTime,
                EndTime = endTime,
                Column = Math.Clamp((int)Math.Floor(xVal * keyCount / 512.0), 0, keyCount - 1),
                IsLongNote = endTime > ho.StartTime + 1
            };
        }).OrderBy(h => h.StartTime).ToList();

        totalNotes = hitObjects.Count;

        // Load fonts
        FontFamily fontFamily = SystemFonts.TryGet("Segoe UI", out var f) ? f : SystemFonts.Get("Arial");
        scoreFont = fontFamily.CreateFont(60, FontStyle.Bold);
        comboFont = fontFamily.CreateFont(85, FontStyle.Bold);
        accuracyFont = fontFamily.CreateFont(40, FontStyle.Regular);
        judgmentFont = fontFamily.CreateFont(48, FontStyle.Bold);
        smallFont = fontFamily.CreateFont(24, FontStyle.Regular);
        titleFont = fontFamily.CreateFont(36, FontStyle.Bold);
        gradeFont = fontFamily.CreateFont(280, FontStyle.Bold);
        statFont = fontFamily.CreateFont(44, FontStyle.Bold);
    }

    /// <summary>
    /// osu-lazer's DifficultyRange calculation: piecewise linear interpolation.
    /// OD 0 → min, OD 5 → mid, OD 10 → max
    /// </summary>
    private static double CalculateDifficultyRange(double od, double min, double mid, double max)
    {
        if (od > 5)
            return mid + (max - mid) * (od - 5) / 5.0;
        if (od < 5)
            return mid + (mid - min) * (od - 5) / 5.0;
        return mid;
    }

    public Image<Rgba32> RenderFrame(double currentTime, double totalDuration)
    {
        ProcessReplayInput(currentTime);

        var image = new Image<Rgba32>(width, height);
        image.Mutate(ctx => ctx.Fill(Color.Black));

        image.Mutate(ctx => ctx.Fill(Color.ParseHex("#0a0a0a"),
            new Rectangle(playfieldX, 0, playfieldWidth, receptorY + 60)));

        DrawColumns(image, currentTime);
        DrawNotes(image, currentTime);

        image.Mutate(ctx => ctx.Fill(Color.White,
            new Rectangle(playfieldX, receptorY, playfieldWidth, 4)));

        DrawReceptors(image, currentTime);
        DrawHPBar(image);
        DrawScore(image);
        DrawAccuracy(image);
        DrawCombo(image);
        DrawJudgment(image, currentTime);
        DrawErrorBar(image, currentTime);
        DrawProgressBar(image, currentTime, totalDuration);

        return image;
    }

    private void ProcessReplayInput(double currentTime)
    {
        int keyStates = GetKeyStatesAtTime(currentTime);
        for (int col = 0; col < keyCount; col++)
            currentKeyStates[col] = (keyStates & (1 << col)) != 0;

        for (int col = 0; col < keyCount; col++)
        {
            bool pressed = currentKeyStates[col];
            bool wasPressed = previousKeyStates[col];

            // Key just pressed - check for note hit
            if (pressed && !wasPressed)
            {
                // Find unhit note in this column within miss window
                var note = hitObjects
                    .Where(h => h.Column == col && !h.HeadHit && Math.Abs(h.StartTime - currentTime) <= hitWindowMiss)
                    .OrderBy(h => Math.Abs(h.StartTime - currentTime))
                    .FirstOrDefault();

                if (note != null)
                {
                    note.HeadHit = true;
                    note.HoldStartTime = currentTime;
                    double error = currentTime - note.StartTime;
                    RegisterHit(Math.Abs(error), error, currentTime);
                }
            }

            // Key released - check for LN tail
            if (!pressed && wasPressed)
            {
                var holdNote = hitObjects
                    .FirstOrDefault(h => h.Column == col && h.IsLongNote && h.HeadHit && !h.TailHit);

                if (holdNote != null)
                {
                    holdNote.TailHit = true;
                    holdNote.ReleaseTime = currentTime;
                    double releaseError = currentTime - holdNote.EndTime;

                    // Early release is bad, on-time release is good
                    if (releaseError < -hitWindowMiss)
                    {
                        // Released way too early - miss
                        RegisterMiss(currentTime);
                    }
                    else
                    {
                        // Tail judgment (more lenient than head)
                        RegisterHit(Math.Abs(releaseError) * 0.5, releaseError, currentTime);
                    }
                }
            }

            previousKeyStates[col] = pressed;
        }

        // Check for missed notes (outside miss window)
        foreach (var note in hitObjects.Where(h => !h.HeadHit && h.StartTime < currentTime - hitWindowMiss))
        {
            note.HeadHit = true;
            note.TailHit = true;
            RegisterMiss(currentTime);
        }
    }

    private void RegisterHit(double absError, double error, double currentTime)
    {
        Judgment judgment;
        int hitValue, hitBonusValue, hitBonus;
        double hitPunishment;

        // Use proper osu!mania judgment names based on hit windows
        if (absError <= hitWindowPerfect)
        {
            judgment = Judgment.Marvelous; // 320 MAX
            hitValue = 320; hitBonusValue = 32; hitBonus = 2; hitPunishment = 0;
            countPerfect++;
        }
        else if (absError <= hitWindowGreat)
        {
            judgment = Judgment.Perfect; // 300
            hitValue = 300; hitBonusValue = 32; hitBonus = 1; hitPunishment = 0;
            countGreat++;
        }
        else if (absError <= hitWindowGood)
        {
            judgment = Judgment.Great; // 200
            hitValue = 200; hitBonusValue = 16; hitBonus = 0; hitPunishment = 8;
            countGood++;
        }
        else if (absError <= hitWindowOk)
        {
            judgment = Judgment.Good; // 100
            hitValue = 100; hitBonusValue = 8; hitBonus = 0; hitPunishment = 24;
            countOk++;
        }
        else if (absError <= hitWindowMeh)
        {
            judgment = Judgment.Bad; // 50
            hitValue = 50; hitBonusValue = 4; hitBonus = 0; hitPunishment = 44;
            countMeh++;
        }
        else
        {
            // Outside all windows - miss
            RegisterMiss(currentTime);
            return;
        }

        bonus = Math.Clamp(bonus + hitBonus - hitPunishment, 0, 100);

        if (totalNotes > 0)
        {
            double baseScore = (1000000.0 * 0.5 / totalNotes) * (hitValue / 320.0);
            double bonusScore = (1000000.0 * 0.5 / totalNotes) * (hitBonusValue * Math.Sqrt(bonus) / 320.0);
            currentScore += (int)(baseScore + bonusScore);
        }

        // Combo: increments on Perfect/Great/Good/Ok, breaks on Meh/Miss
        if (judgment != Judgment.Bad)
        {
            currentCombo++;
            maxCombo = Math.Max(maxCombo, currentCombo);
        }
        else
        {
            currentCombo = 0;
        }

        UpdateAccuracy();
        lastJudgment = judgment;
        lastJudgmentTime = currentTime;

        hitErrors.Add(new HitErrorEntry { Error = error, Judgment = judgment, Time = currentTime });
        if (hitErrors.Count > 40) hitErrors.RemoveAt(0);
    }

    private void RegisterMiss(double currentTime)
    {
        countMiss++;
        bonus = 0;
        currentCombo = 0;
        UpdateAccuracy();
        lastJudgment = Judgment.Miss;
        lastJudgmentTime = currentTime;
    }

    private void UpdateAccuracy()
    {
        int totalHits = countPerfect + countGreat + countGood + countOk + countMeh + countMiss;
        if (totalHits == 0) { currentAccuracy = 100.0; return; }

        // osu!mania accuracy: (320×Perfect + 300×Great + 200×Good + 100×Ok + 50×Meh) / (320×Total)
        double maxScore = totalHits * 320.0;
        double actualScore = countPerfect * 320.0 + countGreat * 300.0 + countGood * 200.0 +
                             countOk * 100.0 + countMeh * 50.0;
        currentAccuracy = (actualScore / maxScore) * 100.0;
    }

    private int GetKeyStatesAtTime(double time)
    {
        if (replayFrames.Count == 0) return 0;
        int left = 0, right = replayFrames.Count - 1;
        while (left < right)
        {
            int mid = (left + right + 1) / 2;
            if (replayFrames[mid].Time <= time) left = mid;
            else right = mid - 1;
        }
        return replayFrames[left].ColumnStates;
    }

    private bool IsKeyPressed(int col, double time) => (GetKeyStatesAtTime(time) & (1 << col)) != 0;

    private void DrawColumns(Image<Rgba32> image, double currentTime)
    {
        for (int col = 0; col < keyCount; col++)
        {
            if (currentKeyStates[col])
            {
                var c = columnColors[col].ToPixel<Rgba32>();
                image.Mutate(ctx => ctx.Fill(new Color(new Rgba32(c.R, c.G, c.B, 60)),
                    new Rectangle(columnX[col], 0, columnWidth, receptorY)));
            }

            image.Mutate(ctx => ctx.DrawLine(Color.ParseHex("#333333"), 1,
                new PointF(columnX[col], 0), new PointF(columnX[col], receptorY + 60)));
        }
        image.Mutate(ctx => ctx.DrawLine(Color.ParseHex("#333333"), 1,
            new PointF(playfieldX + playfieldWidth, 0), new PointF(playfieldX + playfieldWidth, receptorY + 60)));
    }

    private void DrawNotes(Image<Rgba32> image, double currentTime)
    {
        double scrollPixelsPerMs = 0.5 * scrollSpeed;

        foreach (var ho in hitObjects)
        {
            if (!ho.IsLongNote && ho.HeadHit) continue;
            if (ho.IsLongNote && currentTime > ho.EndTime + 100) continue;

            int col = ho.Column;
            int noteX = columnX[col];
            int noteW = columnWidth;
            var noteColor = columnColors[col];

            if (ho.IsLongNote)
            {
                double headTime = ho.HeadHit ? Math.Max(ho.HoldStartTime, ho.StartTime) : ho.StartTime;
                double effectiveHead = ho.HeadHit ? Math.Max(headTime, currentTime) : headTime;

                double headDiff = effectiveHead - currentTime;
                double tailDiff = ho.EndTime - currentTime;

                int headY = receptorY - (int)(headDiff * scrollPixelsPerMs);
                int tailY = receptorY - (int)(tailDiff * scrollPixelsPerMs);

                if (ho.HeadHit && headY > receptorY) headY = receptorY;

                int bodyTop = Math.Min(tailY, headY);
                int bodyH = Math.Abs(headY - tailY);

                if (bodyH > 0 && !ho.TailHit)
                {
                    var bodyTex = skinManager.GetHoldBodyTexture(col);
                    if (bodyTex != null)
                    {
                        DrawStretchedTexture(image, bodyTex, noteX + 15, bodyTop, noteW - 30, bodyH);
                    }
                    else
                    {
                        var c = noteColor.ToPixel<Rgba32>();
                        var bodyColor = new Color(new Rgba32((byte)(c.R * 0.5f), (byte)(c.G * 0.5f), (byte)(c.B * 0.5f), 180));
                        int drawY = Math.Max(0, bodyTop);
                        int drawH = Math.Min(bodyH, height - drawY);
                        if (bodyTop < 0) drawH = bodyH + bodyTop;
                        if (drawH > 0)
                            image.Mutate(ctx => ctx.Fill(bodyColor, new Rectangle(noteX + 18, drawY, noteW - 36, drawH)));
                    }
                }

                if (tailY < height + 50 && tailY > -noteHeight && !ho.TailHit)
                    DrawNote(image, noteX, tailY - noteHeight, noteW, noteHeight, col);
            }

            if (!ho.HeadHit)
            {
                double timeDiff = ho.StartTime - currentTime;
                int noteY = receptorY - (int)(timeDiff * scrollPixelsPerMs);
                if (noteY < height + 50 && noteY > -noteHeight)
                    DrawNote(image, noteX, noteY - noteHeight, noteW, noteHeight, col);
            }
        }
    }

    private void DrawNote(Image<Rgba32> image, int x, int y, int w, int h, int col)
    {
        if (y >= height || y + h < 0) return;

        var noteTexture = skinManager.GetNoteTexture(col);
        if (noteTexture != null)
        {
            DrawTexturePreserveAspect(image, noteTexture, x + 10, y, w - 20, h);
        }
        else
        {
            int drawY = Math.Max(0, y);
            int drawH = h;
            if (y < 0) drawH += y;
            drawH = Math.Min(drawH, height - drawY);
            if (drawH <= 0) return;

            var color = columnColors[col];
            image.Mutate(ctx => ctx.Fill(color, new Rectangle(x + 12, drawY, w - 24, drawH)));

            if (y >= 0 && drawH > 6)
            {
                var c = color.ToPixel<Rgba32>();
                var bright = new Color(new Rgba32(
                    (byte)Math.Min(255, c.R + 70),
                    (byte)Math.Min(255, c.G + 70),
                    (byte)Math.Min(255, c.B + 70), 255));
                image.Mutate(ctx => ctx.Fill(bright, new Rectangle(x + 14, y, w - 28, 6)));
            }
        }
    }

    private void DrawTexturePreserveAspect(Image<Rgba32> image, Image<Rgba32> texture, int x, int y, int targetW, int targetH)
    {
        if (y >= height || y + targetH < 0 || targetW <= 0 || targetH <= 0) return;

        double aspect = (double)texture.Height / texture.Width;
        int scaledH = Math.Max(10, (int)(targetW * aspect));

        using var resized = texture.Clone(ctx => ctx.Resize(Math.Max(1, targetW), Math.Max(1, scaledH)));

        int srcY = 0, dstY = y;
        if (dstY < 0) { srcY = -dstY; dstY = 0; }
        int drawH = Math.Min(scaledH - srcY, height - dstY);
        if (drawH <= 0) return;

        for (int py = 0; py < drawH && (srcY + py) < resized.Height; py++)
        {
            if (dstY + py >= height) break;
            var dstRow = image.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(dstY + py);
            var srcRow = resized.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(srcY + py);

            for (int px = 0; px < targetW && px < resized.Width; px++)
            {
                int dstX = x + px;
                if (dstX < 0 || dstX >= width) continue;
                var src = srcRow[px];
                if (src.A == 0) continue;

                if (src.A == 255) dstRow[dstX] = src;
                else
                {
                    var dst = dstRow[dstX];
                    float a = src.A / 255f;
                    dstRow[dstX] = new Rgba32(
                        (byte)(src.R * a + dst.R * (1 - a)),
                        (byte)(src.G * a + dst.G * (1 - a)),
                        (byte)(src.B * a + dst.B * (1 - a)), 255);
                }
            }
        }
    }

    private void DrawStretchedTexture(Image<Rgba32> image, Image<Rgba32> texture, int x, int y, int w, int h)
    {
        if (y >= height || y + h < 0 || h <= 0 || w <= 0) return;
        using var resized = texture.Clone(ctx => ctx.Resize(Math.Max(1, w), Math.Max(1, h)));

        int dstY = Math.Max(0, y), srcY = y < 0 ? -y : 0;
        int drawH = Math.Min(h - srcY, height - dstY);
        if (drawH <= 0) return;

        for (int py = 0; py < drawH; py++)
        {
            int sp = Math.Min(srcY + py, resized.Height - 1);
            if (sp < 0) continue;
            var dstRow = image.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(dstY + py);
            var srcRow = resized.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(sp);

            for (int px = 0; px < w && px < resized.Width; px++)
            {
                int dstX = x + px;
                if (dstX < 0 || dstX >= width) continue;
                var src = srcRow[px];
                if (src.A > 0)
                {
                    if (src.A == 255) dstRow[dstX] = src;
                    else
                    {
                        var dst = dstRow[dstX];
                        float a = src.A / 255f;
                        dstRow[dstX] = new Rgba32(
                            (byte)(src.R * a + dst.R * (1 - a)),
                            (byte)(src.G * a + dst.G * (1 - a)),
                            (byte)(src.B * a + dst.B * (1 - a)), 255);
                    }
                }
            }
        }
    }

    private void DrawReceptors(Image<Rgba32> image, double currentTime)
    {
        for (int col = 0; col < keyCount; col++)
        {
            bool pressed = currentKeyStates[col];
            var keyTex = skinManager.GetKeyTexture(col, pressed);

            int kx = columnX[col];
            int ky = receptorY + 6;
            int kw = columnWidth;
            int kh = 50;

            if (keyTex != null)
            {
                DrawTexturePreserveAspect(image, keyTex, kx + 10, ky, kw - 20, kh);
            }
            else
            {
                var color = pressed ? Color.White : columnColors[col];
                image.Mutate(ctx => ctx.Fill(color, new Rectangle(kx + 12, ky, kw - 24, 10)));
            }
        }
    }

    private void DrawHPBar(Image<Rgba32> image)
    {
        int hpX = playfieldX + playfieldWidth + 25;
        int hpY = 80, hpW = 18, hpH = receptorY - 80;

        image.Mutate(ctx => ctx.Fill(Color.ParseHex("#1a1a1a"), new Rectangle(hpX, hpY, hpW, hpH)));

        double hp = Math.Max(0, Math.Min(100, currentAccuracy));
        int fill = (int)(hpH * (hp / 100.0));
        var hpColor = hp > 50 ? Color.ParseHex("#44ff44") : hp > 25 ? Color.ParseHex("#ffff44") : Color.ParseHex("#ff4444");

        image.Mutate(ctx => ctx.Fill(hpColor, new Rectangle(hpX, hpY + hpH - fill, hpW, fill)));
        image.Mutate(ctx => ctx.Draw(Color.White, 2, new Rectangle(hpX, hpY, hpW, hpH)));
    }

    private void DrawScore(Image<Rgba32> image)
    {
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(scoreFont) { Origin = new PointF(width - 40, 25), HorizontalAlignment = HorizontalAlignment.Right },
            currentScore.ToString("00000000"), Color.White));
    }

    private void DrawAccuracy(Image<Rgba32> image)
    {
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(accuracyFont) { Origin = new PointF(width - 40, 95), HorizontalAlignment = HorizontalAlignment.Right },
            $"⊙ {currentAccuracy:F2}%", Color.White));
    }

    private void DrawCombo(Image<Rgba32> image)
    {
        if (currentCombo <= 0) return;

        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(comboFont)
            {
                Origin = new PointF(playfieldX + playfieldWidth / 2, receptorY - 60),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            },
            currentCombo.ToString(), Color.White));
    }

    private void DrawJudgment(Image<Rgba32> image, double t)
    {
        if (t - lastJudgmentTime > 350 || lastJudgment == Judgment.None) return;

        var jTex = skinManager.GetJudgmentTexture(lastJudgment);
        if (jTex != null)
        {
            int jw = Math.Clamp(jTex.Width, 80, playfieldWidth - 20);
            int jh = Math.Max(30, (int)(jw * ((double)jTex.Height / jTex.Width)));
            DrawTexturePreserveAspect(image, jTex, playfieldX + playfieldWidth / 2 - jw / 2, receptorY - 160, jw, jh);
        }
        else
        {
            var txt = lastJudgment switch
            {
                Judgment.Marvelous => "MAX", Judgment.Perfect => "300",
                Judgment.Great => "200", Judgment.Good => "100",
                Judgment.Bad => "50", Judgment.Miss => "MISS", _ => ""
            };
            var col = lastJudgment switch
            {
                Judgment.Marvelous => Color.ParseHex("#88ffff"), Judgment.Perfect => Color.ParseHex("#ffff00"),
                Judgment.Great => Color.ParseHex("#88ff88"), Judgment.Good => Color.ParseHex("#0088ff"),
                Judgment.Bad => Color.ParseHex("#888888"), _ => Color.ParseHex("#ff4444")
            };
            image.Mutate(ctx => ctx.DrawText(
                new RichTextOptions(judgmentFont)
                {
                    Origin = new PointF(playfieldX + playfieldWidth / 2, receptorY - 110),
                    HorizontalAlignment = HorizontalAlignment.Center
                }, txt, col));
        }
    }

    private void DrawErrorBar(Image<Rgba32> image, double t)
    {
        int bw = 280, bh = 14;
        int bx = playfieldX + (playfieldWidth - bw) / 2;
        int by = receptorY + 65;

        image.Mutate(ctx => ctx.Fill(Color.ParseHex("#1a1a1a"), new Rectangle(bx, by, bw, bh)));
        image.Mutate(ctx => ctx.DrawLine(Color.White, 2, new PointF(bx + bw / 2, by), new PointF(bx + bw / 2, by + bh)));

        foreach (var e in hitErrors.Where(x => t - x.Time < 2000))
        {
            int mx = bx + (int)Math.Clamp((e.Error + 150) / 300.0 * bw, 0, bw - 3);
            var mc = e.Judgment switch
            {
                Judgment.Marvelous => Color.ParseHex("#00ffff"), Judgment.Perfect => Color.ParseHex("#66ccff"),
                Judgment.Great => Color.ParseHex("#88ff88"), Judgment.Good => Color.ParseHex("#ffaa00"),
                Judgment.Bad => Color.ParseHex("#ff6600"), _ => Color.ParseHex("#ff0000")
            };
            image.Mutate(ctx => ctx.Fill(mc, new Rectangle(mx, by + 2, 3, bh - 4)));
        }

        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(smallFont) { Origin = new PointF(bx - 8, by - 2), HorizontalAlignment = HorizontalAlignment.Right },
            "Early", Color.ParseHex("#666666")));
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(smallFont) { Origin = new PointF(bx + bw + 8, by - 2) },
            "Late", Color.ParseHex("#666666")));
    }

    private void DrawProgressBar(Image<Rgba32> image, double t, double dur)
    {
        int bx = 50, by = height - 25, bw = width - 100, bh = 8;
        double p = dur > 0 ? Math.Clamp(t / dur, 0, 1) : 0;
        image.Mutate(ctx =>
        {
            ctx.Fill(Color.ParseHex("#222222"), new Rectangle(bx, by, bw, bh));
            ctx.Fill(Color.ParseHex("#64c8ff"), new Rectangle(bx, by, (int)(bw * p), bh));
        });
    }

    public Image<Rgba32> RenderResultsScreen()
    {
        var image = new Image<Rgba32>(width, height);
        image.Mutate(ctx => ctx.Fill(Color.Black));

        int panelX = 50, panelY = 120, panelW = 650, panelH = 550;

        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(titleFont) { Origin = new PointF(panelX, 40) },
            $"{beatmapTitle} [{difficultyName}]", Color.White));
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(smallFont) { Origin = new PointF(panelX, 85) },
            $"Played by {replayStats.PlayerName}", Color.ParseHex("#aaaaaa")));
        image.Mutate(ctx => ctx.Fill(Color.ParseHex("#1a4080cc"), new Rectangle(panelX, panelY, panelW, panelH)));

        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(smallFont) { Origin = new PointF(panelX + 25, panelY + 25) },
            "Score", Color.ParseHex("#aaaaaa")));
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(scoreFont) { Origin = new PointF(panelX + 25, panelY + 60) },
            replayStats.TotalScore.ToString("00000000"), Color.White));

        int sy = panelY + 160, ss = 70;
        DrawStatLine(image, panelX + 40, sy, "300", replayStats.Count300, Color.ParseHex("#66ccff"));
        DrawStatLine(image, panelX + 320, sy, "激", replayStats.CountGeki, Color.ParseHex("#ffcc00"));
        DrawStatLine(image, panelX + 40, sy + ss, "100", replayStats.Count100, Color.ParseHex("#88ff88"));
        DrawStatLine(image, panelX + 320, sy + ss, "喝", replayStats.CountKatu, Color.ParseHex("#ffcc00"));
        DrawStatLine(image, panelX + 40, sy + ss * 2, "50", replayStats.Count50, Color.ParseHex("#ffaa00"));
        DrawStatLine(image, panelX + 320, sy + ss * 2, "×", replayStats.CountMiss, Color.ParseHex("#ff4444"));

        int by = sy + ss * 3 + 30;
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(smallFont) { Origin = new PointF(panelX + 40, by) },
            "Combo", Color.ParseHex("#aaaaaa")));
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(statFont) { Origin = new PointF(panelX + 40, by + 35) },
            $"{replayStats.MaxCombo}x", Color.White));

        double finalAcc = CalculateFinalAccuracy();
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(smallFont) { Origin = new PointF(panelX + 320, by) },
            "Accuracy", Color.ParseHex("#aaaaaa")));
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(statFont) { Origin = new PointF(panelX + 320, by + 35) },
            $"{finalAcc:F2}%", Color.White));

        var grade = CalculateGrade(finalAcc);
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(smallFont) { Origin = new PointF(width - 380, panelY + 10) },
            "Ranking", Color.ParseHex("#aaaaaa")));
        image.Mutate(ctx => ctx.DrawText(
            new RichTextOptions(gradeFont) { Origin = new PointF(width - 350, panelY + 50) },
            grade, GetGradeColor(grade)));

        return image;
    }

    private double CalculateFinalAccuracy()
    {
        int total = replayStats.Count300 + replayStats.CountGeki + replayStats.Count100 +
                    replayStats.CountKatu + replayStats.Count50 + replayStats.CountMiss;
        if (total == 0) return 100.0;
        double score = (replayStats.Count300 + replayStats.CountGeki) * 300.0 +
                       replayStats.CountKatu * 200.0 + replayStats.Count100 * 100.0 +
                       replayStats.Count50 * 50.0;
        return score / (total * 300.0) * 100.0;
    }

    private void DrawStatLine(Image<Rgba32> image, int x, int y, string label, int count, Color color)
    {
        image.Mutate(ctx => ctx.DrawText(new RichTextOptions(statFont) { Origin = new PointF(x, y) }, label, color));
        image.Mutate(ctx => ctx.DrawText(new RichTextOptions(statFont) { Origin = new PointF(x + 80, y) }, $"{count}x", Color.White));
    }

    private string CalculateGrade(double acc) => acc switch
    {
        >= 100 => "SS",
        >= 95 when replayStats.CountMiss == 0 => "S",
        >= 90 => "A",
        >= 80 => "B",
        >= 70 => "C",
        _ => "D"
    };

    private Color GetGradeColor(string g) => g switch
    {
        "SS" or "S" => Color.ParseHex("#ffdd00"),
        "A" => Color.ParseHex("#88ff88"),
        "B" => Color.ParseHex("#6699ff"),
        "C" => Color.ParseHex("#cc88ff"),
        _ => Color.ParseHex("#ff6666")
    };

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            skinManager.Dispose();
        }
    }

    private class HitObjectData
    {
        public double StartTime, EndTime;
        public int Column;
        public bool IsLongNote;
        public bool HeadHit;
        public bool TailHit;
        public double HoldStartTime;
        public double ReleaseTime;
    }

    private class HitErrorEntry
    {
        public double Error, Time;
        public Judgment Judgment;
    }
}
