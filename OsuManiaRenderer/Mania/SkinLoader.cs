namespace OsuManiaRenderer.Mania;

/// <summary>
/// Loads and provides osu! skins for mania rendering.
/// </summary>
public class SkinLoader
{
    private readonly string? skinPath;

    public SkinLoader(string? skinPath = null)
    {
        this.skinPath = skinPath;
    }

    /// <summary>
    /// Checks if a skin path is valid and contains skin files.
    /// </summary>
    public bool IsValidSkinPath()
    {
        if (string.IsNullOrEmpty(skinPath))
            return false;

        if (!Directory.Exists(skinPath))
            return false;

        // Check for skin.ini or common skin files
        var skinIniPath = Path.Combine(skinPath, "skin.ini");
        if (File.Exists(skinIniPath))
            return true;

        // Check for common mania skin files
        var maniaFiles = new[]
        {
            "mania-note1.png",
            "mania-key1.png",
            "mania-stage-left.png"
        };

        return maniaFiles.Any(f => File.Exists(Path.Combine(skinPath, f)));
    }

    /// <summary>
    /// Gets the skin directory path if valid.
    /// </summary>
    public string? GetSkinDirectory()
    {
        if (IsValidSkinPath())
            return skinPath;
        return null;
    }

    /// <summary>
    /// Lists available skin elements in the skin directory.
    /// </summary>
    public IEnumerable<string> ListSkinElements()
    {
        if (string.IsNullOrEmpty(skinPath) || !Directory.Exists(skinPath))
            yield break;

        var extensions = new[] { ".png", ".jpg", ".ogg", ".wav", ".mp3", ".ini" };
        
        foreach (var file in Directory.GetFiles(skinPath))
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (extensions.Contains(ext))
                yield return Path.GetFileName(file);
        }
    }

    /// <summary>
    /// Gets the full path to a skin element.
    /// </summary>
    public string? GetSkinElementPath(string elementName)
    {
        if (string.IsNullOrEmpty(skinPath) || !Directory.Exists(skinPath))
            return null;

        var fullPath = Path.Combine(skinPath, elementName);
        return File.Exists(fullPath) ? fullPath : null;
    }

    /// <summary>
    /// Parses skin.ini if it exists and returns relevant mania settings.
    /// </summary>
    public Dictionary<string, string> ParseSkinIni()
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        
        if (string.IsNullOrEmpty(skinPath))
            return settings;

        var skinIniPath = Path.Combine(skinPath, "skin.ini");
        if (!File.Exists(skinIniPath))
            return settings;

        try
        {
            var lines = File.ReadAllLines(skinIniPath);
            string currentSection = "";

            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("//"))
                    continue;

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    currentSection = trimmed[1..^1];
                    continue;
                }

                var colonIndex = trimmed.IndexOf(':');
                if (colonIndex > 0)
                {
                    var key = $"{currentSection}.{trimmed[..colonIndex].Trim()}";
                    var value = trimmed[(colonIndex + 1)..].Trim();
                    settings[key] = value;
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error parsing skin.ini: {ex.Message}");
        }

        return settings;
    }
}
