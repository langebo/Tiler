using System.Text.Json.Serialization;

namespace Tiler.DBus;

// The helper's JSON, verbatim from docs/features/wayland-helper.md ## Identity & interface:
// camelCase keys, and `focused` (not the legacy `focus`) on a window.
public sealed class HelperWindow
{
    [JsonPropertyName("id")]
    public uint Id { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("focused")]
    public bool Focused { get; set; }

    [JsonPropertyName("monitor")]
    public uint Monitor { get; set; }

    [JsonPropertyName("x")]
    public int X { get; set; }

    [JsonPropertyName("y")]
    public int Y { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }
}

public sealed class HelperMonitor
{
    [JsonPropertyName("id")]
    public uint Id { get; set; }

    [JsonPropertyName("x")]
    public int X { get; set; }

    [JsonPropertyName("y")]
    public int Y { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("workX")]
    public int WorkX { get; set; }

    [JsonPropertyName("workY")]
    public int WorkY { get; set; }

    [JsonPropertyName("workW")]
    public int WorkW { get; set; }

    [JsonPropertyName("workH")]
    public int WorkH { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}
