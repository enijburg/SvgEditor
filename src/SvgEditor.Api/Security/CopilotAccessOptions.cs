namespace SvgEditor.Api.Security;

/// <summary>Single-operator development access only. Production access is deliberately not enabled.</summary>
public sealed class CopilotAccessOptions
{
    public bool Enabled { get; set; }
    public string? AccessToken { get; set; }
    public string[] AllowedOrigins { get; set; } = [];

    public bool IsConfigured => Enabled && IsToken(AccessToken);

    internal static bool IsToken(string? value) =>
        value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    public static bool IsHttpsOrigin(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
        string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
}
