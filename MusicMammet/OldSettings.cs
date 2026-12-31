using System.Collections.Generic;
using System.Text.Json;

namespace MusicMammet;

/// <summary>
/// Reads a settings file from Faded Copy Check, this plugin's old name. Its type names point at an assembly that no
/// longer exists, so it's read by hand.
/// </summary>
public static class OldSettings
{
    public static void Read(string json, out bool? showCraft, out int? tooltipArray, Dictionary<ulong, string> retainerNames)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        showCraft = root.TryGetProperty("ShowCraft", out var show) && show.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? show.GetBoolean() : null;
        tooltipArray = root.TryGetProperty("TooltipArray", out var array) && array.ValueKind == JsonValueKind.Number && array.TryGetInt32(out var n)
            ? n : null;
        if (root.TryGetProperty("RetainerNames", out var names) && names.ValueKind == JsonValueKind.Object)
            foreach (var p in names.EnumerateObject())
                if (ulong.TryParse(p.Name, out var id) && p.Value.ValueKind == JsonValueKind.String)
                    retainerNames[id] = p.Value.GetString()!;
    }
}
