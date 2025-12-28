using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Graphics.Textures;
using osu.Game.Beatmaps;
using osu.Game.IO;
using osu.Game.Rulesets.Mania;
using osu.Game.Skinning;
using osu.Game.Storyboards;
using SevenZip.Compression.LZMA;
using BeatmapDecoder = osu.Game.Beatmaps.Formats.Decoder;

namespace OsuManiaRenderer.Rendering;

/// <summary>
/// Loads replay (.osr) and beatmap (.osu) files for rendering.
/// Uses a simplified approach to avoid complex osu.Game Score API.
/// </summary>
public class ReplayBeatmapLoader
{
    private readonly string beatmapPath;
    private readonly string replayPath;
    private readonly string? skinPath;

    public Beatmap? LoadedBeatmap { get; private set; }
    public ReplayData? LoadedReplay { get; private set; }

    public ReplayBeatmapLoader(string beatmapPath, string replayPath, string? skinPath = null)
    {
        this.beatmapPath = beatmapPath;
        this.replayPath = replayPath;
        this.skinPath = skinPath;
    }

    /// <summary>
    /// Loads the beatmap from the .osu file.
    /// </summary>
    public Beatmap LoadBeatmap()
    {
        if (!File.Exists(beatmapPath))
            throw new FileNotFoundException($"Beatmap file not found: {beatmapPath}");

        using var stream = File.OpenRead(beatmapPath);
        using var reader = new LineBufferedReader(stream);

        var decoder = BeatmapDecoder.GetDecoder<Beatmap>(reader);
        LoadedBeatmap = decoder.Decode(reader);

        return LoadedBeatmap;
    }

    /// <summary>
    /// Loads the replay header and basic data.
    /// </summary>
    public ReplayData LoadReplay()
    {
        if (!File.Exists(replayPath))
            throw new FileNotFoundException($"Replay file not found: {replayPath}");

        using var stream = File.OpenRead(replayPath);
        using var reader = new BinaryReader(stream);

        var replay = new ReplayData();
        
        // Read replay header
        replay.RulesetId = reader.ReadByte();
        replay.GameVersion = reader.ReadInt32();
        replay.BeatmapHash = ReadOsuString(reader);
        replay.PlayerName = ReadOsuString(reader);
        replay.ReplayHash = ReadOsuString(reader);
        
        replay.Count300 = reader.ReadInt16();
        replay.Count100 = reader.ReadInt16();
        replay.Count50 = reader.ReadInt16();
        replay.CountGeki = reader.ReadInt16();
        replay.CountKatu = reader.ReadInt16();
        replay.CountMiss = reader.ReadInt16();
        
        replay.TotalScore = reader.ReadInt32();
        replay.MaxCombo = reader.ReadInt16();
        replay.IsPerfect = reader.ReadByte() == 1;
        replay.Mods = reader.ReadInt32();
        
        // Skip life bar graph
        ReadOsuString(reader);
        
        // Timestamp
        replay.Timestamp = reader.ReadInt64();
        
        // Read and decompress replay data
        var replayLength = reader.ReadInt32();
        if (replayLength > 0)
        {
            var compressedData = reader.ReadBytes(replayLength);
            replay.ReplayFrameData = DecompressLzma(compressedData);
        }

        LoadedReplay = replay;
        return replay;
    }

    /// <summary>
    /// Decompresses LZMA data using LZMA-SDK.
    /// </summary>
    private string DecompressLzma(byte[] compressedData)
    {
        try
        {
            using var inputStream = new MemoryStream(compressedData);
            using var outputStream = new MemoryStream();
            
            // Read LZMA properties (5 bytes)
            var properties = new byte[5];
            if (inputStream.Read(properties, 0, 5) != 5)
                throw new InvalidDataException("Could not read LZMA properties");
            
            // Read decompressed size (8 bytes, little-endian)
            var fileLengthBytes = new byte[8];
            if (inputStream.Read(fileLengthBytes, 0, 8) != 8)
                throw new InvalidDataException("Could not read decompressed size");
            var decompressedSize = BitConverter.ToInt64(fileLengthBytes, 0);
            
            // Use LZMA-SDK decoder
            var decoder = new Decoder();
            decoder.SetDecoderProperties(properties);
            
            // Calculate compressed size (total - 13 bytes header)
            long compressedSize = compressedData.Length - 13;
            
            decoder.Code(inputStream, outputStream, compressedSize, decompressedSize, null);
            
            return System.Text.Encoding.UTF8.GetString(outputStream.ToArray());
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Warning: LZMA decompression failed: {ex.Message}");
            return string.Empty;
        }
    }

    private static string ReadOsuString(BinaryReader reader)
    {
        var exists = reader.ReadByte();
        if (exists == 0x00)
            return string.Empty;
        
        // Read ULEB128-encoded length
        int length = 0;
        int shift = 0;
        byte current;
        do
        {
            current = reader.ReadByte();
            length |= (current & 0x7F) << shift;
            shift += 7;
        } while ((current & 0x80) != 0);

        var bytes = reader.ReadBytes(length);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// Gets the total duration of the beatmap in milliseconds.
    /// </summary>
    public double GetBeatmapDuration()
    {
        if (LoadedBeatmap == null)
            throw new InvalidOperationException("Beatmap must be loaded first");

        var hitObjects = LoadedBeatmap.HitObjects;
        if (hitObjects.Count == 0)
            return 0;

        double maxEndTime = 0;
        foreach (var ho in hitObjects)
        {
            double endTime = ho.StartTime;
            var endTimeProp = ho.GetType().GetProperty("EndTime");
            if (endTimeProp != null)
            {
                var value = endTimeProp.GetValue(ho);
                if (value is double endTimeValue)
                    endTime = endTimeValue;
            }
            
            if (endTime > maxEndTime)
                maxEndTime = endTime;
        }
        return maxEndTime;
    }

    /// <summary>
    /// Gets the audio file path from the beatmap.
    /// </summary>
    public string? GetAudioPath()
    {
        if (LoadedBeatmap == null)
            return null;
            
        var audioFile = LoadedBeatmap.BeatmapInfo.Metadata.AudioFile;
        if (string.IsNullOrEmpty(audioFile))
            return null;
            
        var beatmapDir = Path.GetDirectoryName(beatmapPath);
        if (beatmapDir == null)
            return null;
            
        var audioPath = Path.Combine(beatmapDir, audioFile);
        return File.Exists(audioPath) ? audioPath : null;
    }
}

/// <summary>
/// Simple replay data container.
/// </summary>
public class ReplayData
{
    public byte RulesetId { get; set; }
    public int GameVersion { get; set; }
    public string BeatmapHash { get; set; } = "";
    public string PlayerName { get; set; } = "";
    public string ReplayHash { get; set; } = "";
    public short Count300 { get; set; }
    public short Count100 { get; set; }
    public short Count50 { get; set; }
    public short CountGeki { get; set; }
    public short CountKatu { get; set; }
    public short CountMiss { get; set; }
    public int TotalScore { get; set; }
    public short MaxCombo { get; set; }
    public bool IsPerfect { get; set; }
    public int Mods { get; set; }
    public long Timestamp { get; set; }
    public string ReplayFrameData { get; set; } = "";
    
    /// <summary>
    /// Parse replay frames from the raw data.
    /// </summary>
    public List<ReplayFrame> ParseFrames()
    {
        var frames = new List<ReplayFrame>();
        
        if (string.IsNullOrEmpty(ReplayFrameData))
            return frames;

        var rawFrames = ReplayFrameData.Split(',', StringSplitOptions.RemoveEmptyEntries);
        double lastTime = 0;

        foreach (var frameData in rawFrames)
        {
            var parts = frameData.Split('|');
            if (parts.Length < 4) continue;

            if (!long.TryParse(parts[0], out var w)) continue;
            if (!float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)) continue;

            double time = lastTime + w;
            lastTime = time;

            if (w == -12345) continue; // Seed frame, skip

            frames.Add(new ReplayFrame
            {
                Time = time,
                ColumnStates = (int)x
            });
        }

        return frames;
    }
}

/// <summary>
/// A single replay frame.
/// </summary>
public class ReplayFrame
{
    public double Time { get; set; }
    public int ColumnStates { get; set; }
    
    /// <summary>
    /// Check if a specific column is pressed.
    /// </summary>
    public bool IsColumnPressed(int column) => (ColumnStates & (1 << column)) != 0;
}
