using System.Text.Json;

namespace SvgEditor.Web.Shared.Storage;

/// <summary>Shared JSON settings for browser persistence and test storage.</summary>
public static class StorageJson
{
    // An imported SVG group contributes both a JSON object and a children array.
    private static readonly JsonSerializerOptions Options = new() { MaxDepth = 160 };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
