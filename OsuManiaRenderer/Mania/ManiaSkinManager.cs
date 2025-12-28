using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OsuManiaRenderer.Mania;

/// <summary>
/// Comprehensive skin loader that parses skin.ini and loads textures for mania.
/// </summary>
public class ManiaSkinManager : IDisposable
{
    private readonly string? skinPath;
    private readonly Dictionary<string, Image<Rgba32>> textures = new();
    private readonly Dictionary<string, string> skinSettings = new();
    private bool disposed;

    // Per-column configuration
    public string[] NoteImagePaths { get; private set; } = Array.Empty<string>();
    public string[] NoteImageHPaths { get; private set; } = Array.Empty<string>(); // Hold head
    public string[] NoteImageLPaths { get; private set; } = Array.Empty<string>(); // Hold body
    public string[] NoteImageTPaths { get; private set; } = Array.Empty<string>(); // Hold tail
    public string[] KeyImagePaths { get; private set; } = Array.Empty<string>();
    public string[] KeyImageDPaths { get; private set; } = Array.Empty<string>(); // Pressed

    // Mania-specific settings
    public int Keys { get; private set; } = 4;
    public bool KeysUnderNotes { get; private set; } = false;
    public int[] ColumnWidths { get; private set; } = Array.Empty<int>();
    public int ColumnSpacing { get; private set; } = 0;
    public int HitPosition { get; private set; } = 402;
    public int ColumnStart { get; private set; } = 136;
    public bool SkinLoaded { get; private set; } = false;

    public ManiaSkinManager(string? skinPath = null, int keyCount = 4)
    {
        this.skinPath = skinPath;
        this.Keys = keyCount;
        
        // Initialize arrays
        NoteImagePaths = new string[keyCount];
        NoteImageHPaths = new string[keyCount];
        NoteImageLPaths = new string[keyCount];
        NoteImageTPaths = new string[keyCount];
        KeyImagePaths = new string[keyCount];
        KeyImageDPaths = new string[keyCount];
        ColumnWidths = new int[keyCount];
        
        for (int i = 0; i < keyCount; i++)
        {
            ColumnWidths[i] = 60;
        }
        
        if (!string.IsNullOrEmpty(skinPath) && Directory.Exists(skinPath))
        {
            Console.WriteLine($"  Loading skin from: {skinPath}");
            LoadSkinIni();
            LoadTextures();
            SkinLoaded = textures.Count > 0;
            Console.WriteLine($"  Loaded {textures.Count} skin textures");
        }
    }

    /// <summary>
    /// Parses the skin.ini file for mania-specific settings.
    /// </summary>
    private void LoadSkinIni()
    {
        var skinIniPath = Path.Combine(skinPath!, "skin.ini");
        if (!File.Exists(skinIniPath))
        {
            Console.WriteLine("  Warning: skin.ini not found");
            return;
        }

        try
        {
            var lines = File.ReadAllLines(skinIniPath);
            string currentSection = "";
            int currentManiaKeys = 0;
            bool inTargetSection = false;

            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("//"))
                    continue;

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    currentSection = trimmed[1..^1];
                    
                    // Check for [Mania] section with specific key count
                    if (currentSection == "Mania")
                    {
                        // Generic mania section, will check Keys property
                        currentManiaKeys = 0;
                        inTargetSection = false;
                    }
                    else if (currentSection.StartsWith("Mania"))
                    {
                        var keysPart = currentSection.Replace("Mania", "").Trim();
                        if (int.TryParse(keysPart, out var k))
                        {
                            currentManiaKeys = k;
                            inTargetSection = (k == Keys);
                        }
                    }
                    continue;
                }

                var colonIndex = trimmed.IndexOf(':');
                if (colonIndex <= 0)
                    continue;

                var key = trimmed[..colonIndex].Trim();
                var value = trimmed[(colonIndex + 1)..].Trim();

                // Parse Keys definition in generic [Mania] section
                if (currentSection == "Mania" && key.Equals("Keys", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(value, out var k))
                    {
                        currentManiaKeys = k;
                        inTargetSection = (k == Keys);
                    }
                    continue;
                }

                // Parse mania-specific settings for our key count
                if (inTargetSection || (currentSection == "Mania" && currentManiaKeys == Keys))
                {
                    ParseManiaSetting(key, value);
                }
            }

            Console.WriteLine($"  Parsed skin.ini for {Keys}K mode");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  Warning: Error parsing skin.ini: {ex.Message}");
        }
    }

    private void ParseManiaSetting(string key, string value)
    {
        var keyLower = key.ToLowerInvariant();
        
        // Column settings
        if (keyLower == "keysundernotes")
            KeysUnderNotes = value == "1";
        else if (keyLower == "hitposition" && int.TryParse(value, out var hp))
            HitPosition = hp;
        else if (keyLower == "columnstart" && int.TryParse(value, out var cs))
            ColumnStart = cs;
        else if (keyLower == "columnwidth")
        {
            var widths = value.Split(',');
            for (int i = 0; i < Math.Min(widths.Length, Keys); i++)
            {
                if (int.TryParse(widths[i].Trim(), out var w))
                    ColumnWidths[i] = w;
            }
        }
        
        // Note images per column
        else if (key.StartsWith("NoteImage") && !key.EndsWith("H") && !key.EndsWith("L") && !key.EndsWith("T"))
        {
            var colStr = key.Replace("NoteImage", "");
            if (int.TryParse(colStr, out var col) && col >= 0 && col < Keys)
                NoteImagePaths[col] = value;
        }
        else if (key.StartsWith("NoteImage") && key.EndsWith("H"))
        {
            var colStr = key.Replace("NoteImage", "").Replace("H", "");
            if (int.TryParse(colStr, out var col) && col >= 0 && col < Keys)
                NoteImageHPaths[col] = value;
        }
        else if (key.StartsWith("NoteImage") && key.EndsWith("L"))
        {
            var colStr = key.Replace("NoteImage", "").Replace("L", "");
            if (int.TryParse(colStr, out var col) && col >= 0 && col < Keys)
                NoteImageLPaths[col] = value;
        }
        else if (key.StartsWith("NoteImage") && key.EndsWith("T"))
        {
            var colStr = key.Replace("NoteImage", "").Replace("T", "");
            if (int.TryParse(colStr, out var col) && col >= 0 && col < Keys)
                NoteImageTPaths[col] = value;
        }
        
        // Key images per column
        else if (key.StartsWith("KeyImage") && !key.EndsWith("D"))
        {
            var colStr = key.Replace("KeyImage", "");
            if (int.TryParse(colStr, out var col) && col >= 0 && col < Keys)
                KeyImagePaths[col] = value;
        }
        else if (key.StartsWith("KeyImage") && key.EndsWith("D"))
        {
            var colStr = key.Replace("KeyImage", "").Replace("D", "");
            if (int.TryParse(colStr, out var col) && col >= 0 && col < Keys)
                KeyImageDPaths[col] = value;
        }
    }

    /// <summary>
    /// Loads texture images from the skin directory.
    /// </summary>
    private void LoadTextures()
    {
        if (skinPath == null) return;

        // Load note textures for each column
        for (int i = 0; i < Keys; i++)
        {
            if (!string.IsNullOrEmpty(NoteImagePaths[i]))
                LoadTexture($"note{i}", NoteImagePaths[i]);
            if (!string.IsNullOrEmpty(NoteImageHPaths[i]))
                LoadTexture($"noteH{i}", NoteImageHPaths[i]);
            if (!string.IsNullOrEmpty(NoteImageLPaths[i]))
                LoadTexture($"noteL{i}", NoteImageLPaths[i]);
            if (!string.IsNullOrEmpty(NoteImageTPaths[i]))
                LoadTexture($"noteT{i}", NoteImageTPaths[i]);
            if (!string.IsNullOrEmpty(KeyImagePaths[i]))
                LoadTexture($"key{i}", KeyImagePaths[i]);
            if (!string.IsNullOrEmpty(KeyImageDPaths[i]))
                LoadTexture($"keyD{i}", KeyImageDPaths[i]);
        }

        // Load hit/judgment textures
        LoadTextureByName("mania-hit0");
        LoadTextureByName("mania-hit50");
        LoadTextureByName("mania-hit100");
        LoadTextureByName("mania-hit200");
        LoadTextureByName("mania-hit300");
        LoadTextureByName("mania-hit300g");
        
        // Load stage textures
        LoadTextureByName("mania-stage-left");
        LoadTextureByName("mania-stage-right");
        LoadTextureByName("mania-stage-hint");
        LoadTextureByName("mania-stage-light");
    }

    private void LoadTexture(string key, string relativePath)
    {
        // Replace backslash with proper path separator
        relativePath = relativePath.Replace('\\', Path.DirectorySeparatorChar);
        
        var extensions = new[] { ".png", "@2x.png", ".jpg", "" };
        
        foreach (var ext in extensions)
        {
            var path = Path.Combine(skinPath!, relativePath + ext);
            if (File.Exists(path))
            {
                try
                {
                    textures[key] = Image.Load<Rgba32>(path);
                    return;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  Warning: Failed to load {path}: {ex.Message}");
                }
            }
        }
    }

    private void LoadTextureByName(string name)
    {
        var extensions = new[] { ".png", "@2x.png", ".jpg" };
        
        foreach (var ext in extensions)
        {
            var path = Path.Combine(skinPath!, name + ext);
            if (File.Exists(path))
            {
                try
                {
                    textures[name] = Image.Load<Rgba32>(path);
                    return;
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// Gets the note texture for a specific column.
    /// </summary>
    public Image<Rgba32>? GetNoteTexture(int column)
    {
        return textures.TryGetValue($"note{column}", out var tex) ? tex : null;
    }

    /// <summary>
    /// Gets the hold body texture for a specific column.
    /// </summary>
    public Image<Rgba32>? GetHoldBodyTexture(int column)
    {
        return textures.TryGetValue($"noteL{column}", out var tex) ? tex : null;
    }

    /// <summary>
    /// Gets the hold tail texture for a specific column.
    /// </summary>
    public Image<Rgba32>? GetHoldTailTexture(int column)
    {
        return textures.TryGetValue($"noteT{column}", out var tex) ? tex : null;
    }

    /// <summary>
    /// Gets the key texture for a specific column.
    /// </summary>
    public Image<Rgba32>? GetKeyTexture(int column, bool pressed)
    {
        var key = pressed ? $"keyD{column}" : $"key{column}";
        return textures.TryGetValue(key, out var tex) ? tex : null;
    }

    /// <summary>
    /// Gets the judgment texture.
    /// </summary>
    public Image<Rgba32>? GetJudgmentTexture(Judgment judgment)
    {
        var name = judgment switch
        {
            Judgment.Marvelous => "mania-hit300g",
            Judgment.Perfect => "mania-hit300",
            Judgment.Great => "mania-hit200",
            Judgment.Good => "mania-hit100",
            Judgment.Bad => "mania-hit50",
            Judgment.Miss => "mania-hit0",
            _ => null
        };
        
        return name != null && textures.TryGetValue(name, out var tex) ? tex : null;
    }

    /// <summary>
    /// Gets a raw texture by key.
    /// </summary>
    public Image<Rgba32>? GetTexture(string key)
    {
        return textures.TryGetValue(key, out var tex) ? tex : null;
    }

    /// <summary>
    /// Gets default colors for column count (fallback when no skin textures).
    /// </summary>
    public static Color[] GetDefaultColors(int keyCount)
    {
        return keyCount switch
        {
            4 => new[] { Color.ParseHex("#ff9944"), Color.ParseHex("#4499ff"), Color.ParseHex("#4499ff"), Color.ParseHex("#ff9944") },
            5 => new[] { Color.ParseHex("#aa44ff"), Color.ParseHex("#4499ff"), Color.ParseHex("#ffff44"), Color.ParseHex("#4499ff"), Color.ParseHex("#aa44ff") },
            6 => new[] { Color.ParseHex("#4499ff"), Color.ParseHex("#ff9944"), Color.ParseHex("#ffffff"), Color.ParseHex("#ffffff"), Color.ParseHex("#ff9944"), Color.ParseHex("#4499ff") },
            7 => new[] { Color.ParseHex("#aa44ff"), Color.ParseHex("#4499ff"), Color.ParseHex("#ff9944"), Color.ParseHex("#ffff44"), Color.ParseHex("#ff9944"), Color.ParseHex("#4499ff"), Color.ParseHex("#aa44ff") },
            _ => Enumerable.Range(0, keyCount).Select(i => Color.ParseHex("#ffffff")).ToArray()
        };
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        
        foreach (var tex in textures.Values)
            tex.Dispose();
        textures.Clear();
    }
}

/// <summary>
/// Hit judgment types.
/// </summary>
public enum Judgment
{
    None,
    Marvelous,
    Perfect,
    Great,
    Good,
    Bad,
    Miss
}
