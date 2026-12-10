using System.Net.Http.Json;
using SvgEditor.Api.Contracts;

namespace SvgEditor.Web.Features.Copilot.Services;

public sealed class CopilotApiClient(HttpClient httpClient)
{
    public async Task<PlanResponse?> PlanAsync(PlanRequest request, CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync("/api/copilot/plan", request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PlanResponse>(cancellationToken);
    }

    public async Task<ApplyResponse?> ApplyAsync(ApplyRequest request, CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync("/api/copilot/apply", request, cancellationToken);

        // Read the response even for non-success status codes (409, 400 contain ApplyResponse)
        return await response.Content.ReadFromJsonAsync<ApplyResponse>(cancellationToken);
    }
}
