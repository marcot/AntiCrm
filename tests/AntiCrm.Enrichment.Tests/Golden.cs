using System.Text.Json;

namespace AntiCrm.Enrichment.Tests;

public static class Golden
{
    public static JsonElement Load(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", name))).RootElement;

    public static string? Str(this JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : e.GetString();

    public static List<string> Strs(this JsonElement e) => e.EnumerateArray().Select(x => x.GetString()!).ToList();
}
