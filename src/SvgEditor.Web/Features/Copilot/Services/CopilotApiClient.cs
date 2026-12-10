using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using SvgEditor.Api.Contracts;

namespace SvgEditor.Web.Features.Copilot.Services;

public sealed class CopilotApiClient(HttpClient httpClient)
{
    public static bool IsOperatorCredential(string? value) =>
        value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    public async Task<PlanResponse?> PlanAsync(PlanRequest request, string credential, CancellationToken cancellationToken = default)
    {
        using var message = CreateRequest("/api/copilot/plan", request, credential);
        using var response = await httpClient.SendAsync(message, cancellationToken);
        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<PlanResponse>(cancellationToken);
    }

    public async Task<ApplyResponse?> ApplyAsync(ApplyRequest request, string credential, CancellationToken cancellationToken = default)
    {
        using var message = CreateRequest("/api/copilot/apply", request, credential);
        using var response = await httpClient.SendAsync(message, cancellationToken);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
        {
            try
            {
                return await response.Content.ReadFromJsonAsync<ApplyResponse>(cancellationToken);
            }
            catch (JsonException)
            {
                return new ApplyResponse { Success = false, Message = "Plan rejected. Request a new plan.", AppliedCommands = 0 };
            }
        }

        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<ApplyResponse>(cancellationToken);
    }

    private HttpRequestMessage CreateRequest<T>(string path, T request, string credential)
    {
        if (httpClient.BaseAddress is not { IsAbsoluteUri: true } origin ||
            origin.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(origin.UserInfo))
            throw new InvalidOperationException("Copilot requires a configured HTTPS API endpoint.");
        if (!IsOperatorCredential(credential))
            throw new InvalidOperationException("Enter a valid local operator credential.");

        var message = new HttpRequestMessage(HttpMethod.Post, new Uri(origin, path));
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        message.Content = JsonContent.Create(request);
        return message;
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;

        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "The operator credential was rejected.",
            HttpStatusCode.Forbidden => "Copilot access is forbidden.",
            HttpStatusCode.ServiceUnavailable => "Copilot is disabled or not configured on the local API.",
            HttpStatusCode.TooManyRequests => "Copilot request limit reached.",
            HttpStatusCode.RequestEntityTooLarge => "The Copilot request is too large.",
            HttpStatusCode.BadRequest => "The Copilot request is invalid.",
            _ => "The Copilot API request failed."
        };
        throw new HttpRequestException(message, null, response.StatusCode);
    }
}
