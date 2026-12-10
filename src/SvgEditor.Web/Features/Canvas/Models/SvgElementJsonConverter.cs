using System.Text.Json;
using System.Text.Json.Serialization;

namespace SvgEditor.Web.Features.Canvas.Models;

/// <summary>Stable persistence contract: only source data, never derived geometry properties.</summary>
public sealed class SvgElementJsonConverter : JsonConverter<SvgElement>
{
    public override SvgElement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var source = document.RootElement;
        var id = RequiredString(source, "Id");
        var tag = RequiredString(source, "Tag");
        var kind = source.TryGetProperty("Kind", out _) ? RequiredString(source, "Kind") : tag;
        var attributes = Required<Dictionary<string, string>>(source, "Attributes", options);
        if (string.IsNullOrWhiteSpace(id) || attributes.Any(pair => pair.Value is null))
            throw new JsonException("Invalid stored SVG element identity or attributes.");

        if (kind is not ("unknown" or "comment") && kind != tag)
            throw new JsonException("Stored SVG element kind does not match its tag.");

        return kind switch
        {
            "rect" => new SvgRect { Id = id, Attributes = attributes },
            "circle" => new SvgCircle { Id = id, Attributes = attributes },
            "ellipse" => new SvgEllipse { Id = id, Attributes = attributes },
            "line" => new SvgLine { Id = id, Attributes = attributes },
            "polyline" => new SvgPolyline { Id = id, Attributes = attributes },
            "polygon" => new SvgPolygon { Id = id, Attributes = attributes },
            "path" => new SvgPath { Id = id, Attributes = attributes },
            "image" => new SvgImage { Id = id, Attributes = attributes },
            "text" => new SvgText
            {
                Id = id, Attributes = attributes, Content = RequiredString(source, "Content")
            },
            "g" => new SvgGroup
            {
                Id = id, Attributes = attributes, Children = Required<List<SvgElement>>(source, "Children", options)
            },
            "comment" or "#comment" when tag == "#comment" => new SvgComment
            {
                Id = id, Attributes = attributes, Text = RequiredString(source, "Text")
            },
            "unknown" => new SvgUnknown(tag)
            {
                Id = id, Attributes = attributes,
                NamespaceUri = RequiredString(source, "NamespaceUri"),
                InnerXml = RequiredString(source, "InnerXml")
            },
            _ => throw new JsonException("Unsupported or incomplete stored SVG element. Reopen the original SVG file.")
        };
    }

    private static string RequiredString(JsonElement source, string name)
    {
        if (source.ValueKind != JsonValueKind.Object ||
            !source.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw new JsonException($"Stored SVG element is missing '{name}'. Reopen the original SVG file.");
        return value.GetString()!;
    }

    private static T Required<T>(JsonElement source, string name, JsonSerializerOptions options) where T : class
    {
        if (!source.TryGetProperty(name, out var value))
            throw new JsonException($"Stored SVG element is missing '{name}'. Reopen the original SVG file.");
        return value.Deserialize<T>(options) ?? throw new JsonException($"Invalid stored SVG element '{name}'.");
    }

    public override void Write(Utf8JsonWriter writer, SvgElement value, JsonSerializerOptions options)
    {
        var kind = value switch
        {
            SvgUnknown => "unknown",
            SvgComment => "comment",
            SvgRect or SvgCircle or SvgEllipse or SvgLine or SvgPolyline or SvgPolygon or
                SvgPath or SvgImage or SvgText or SvgGroup => value.Tag,
            _ => throw new JsonException("Unsupported SVG element type.")
        };

        writer.WriteStartObject();
        writer.WriteString("Kind", kind);
        writer.WriteString("Tag", value.Tag);
        writer.WriteString("Id", value.Id);
        writer.WritePropertyName("Attributes");
        JsonSerializer.Serialize(writer, value.Attributes, options);

        switch (value)
        {
            case SvgGroup group:
                writer.WritePropertyName("Children");
                JsonSerializer.Serialize(writer, group.Children, options);
                break;
            case SvgText text:
                writer.WriteString("Content", text.Content);
                break;
            case SvgComment comment:
                writer.WriteString("Text", comment.Text);
                break;
            case SvgUnknown unknown:
                writer.WriteString("NamespaceUri", unknown.NamespaceUri);
                writer.WriteString("InnerXml", unknown.InnerXml);
                break;
        }

        writer.WriteEndObject();
    }
}
