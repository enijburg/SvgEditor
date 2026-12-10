using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace SvgEditor.Api.Security;

internal sealed class CopilotOperatorAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    IOptions<CopilotAccessOptions> access)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    internal const string SchemeName = "CopilotOperator";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!access.Value.IsConfigured || !Request.IsHttps)
            return Task.FromResult(AuthenticateResult.Fail("Copilot access is unavailable."));

        if (Request.Headers.Authorization.Count != 1 ||
            !AuthenticationHeaderValue.TryParse(Request.Headers.Authorization.ToString(), out var header) ||
            !string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) ||
            !CopilotAccessOptions.IsToken(header.Parameter))
            return Task.FromResult(AuthenticateResult.NoResult());

        var expected = Encoding.ASCII.GetBytes(access.Value.AccessToken!);
        var supplied = Encoding.ASCII.GetBytes(header.Parameter!);
        var valid = CryptographicOperations.FixedTimeEquals(expected, supplied);
        CryptographicOperations.ZeroMemory(expected);
        CryptographicOperations.ZeroMemory(supplied);
        if (!valid)
            return Task.FromResult(AuthenticateResult.Fail("Invalid operator credential."));

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "local-operator")], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }
}
