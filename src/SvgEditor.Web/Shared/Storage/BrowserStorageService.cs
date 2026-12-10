using Microsoft.JSInterop;

namespace SvgEditor.Web.Shared.Storage;

public sealed class BrowserStorageService(IJSRuntime jsRuntime) : IStorageService
{
    public async Task<T?> GetAsync<T>(string key)
    {
        string? json;
        try
        {
            json = await jsRuntime.InvokeAsync<string?>("svgEditorStorage.getItem", key);
        }
        catch (Exception exception) when (exception is JSException or OperationCanceledException or InvalidOperationException)
        {
            // A failed read is not equivalent to a missing key. The restore
            // workflow must report failure and preserve the original value.
            throw new InvalidOperationException("Unable to read browser storage.", exception);
        }

        if (json is null) return default;
        return StorageJson.Deserialize<T>(json);
    }

    public async Task SetAsync<T>(string key, T value)
    {
        var json = StorageJson.Serialize(value);
        try
        {
            await jsRuntime.InvokeVoidAsync("svgEditorStorage.setItem", key, json);
        }
        catch (Exception exception) when (exception is JSException or OperationCanceledException or InvalidOperationException)
        {
            // Propagate write failures to the autosave error-reporting boundary.
            throw new InvalidOperationException("Unable to write browser storage.", exception);
        }
    }

    public async Task RemoveAsync(string key)
    {
        try
        {
            await jsRuntime.InvokeVoidAsync("svgEditorStorage.removeItem", key);
        }
        catch (Exception exception) when (exception is JSException or OperationCanceledException or InvalidOperationException)
        {
            throw new InvalidOperationException("Unable to remove the browser storage value.", exception);
        }
    }
}
