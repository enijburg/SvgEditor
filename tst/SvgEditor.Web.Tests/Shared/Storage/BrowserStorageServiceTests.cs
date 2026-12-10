using Microsoft.JSInterop;
using SvgEditor.Web.Shared.Storage;

namespace SvgEditor.Web.Tests.Shared.Storage;

[TestClass]
public sealed class BrowserStorageServiceTests
{
    private sealed class FailingRuntime(Exception failure) : IJSRuntime
    {
        public string? InvokedIdentifier { get; private set; }

        // Implement both overloads directly. BL0016 treats calls to methods
        // on an IJSRuntime implementation as interop, even in a test double.
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            InvokedIdentifier = identifier;
            return ValueTask.FromException<TValue>(failure);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            InvokedIdentifier = identifier;
            return ValueTask.FromException<TValue>(failure);
        }
    }

    [TestMethod]
    [DataRow("getItem", false)]
    [DataRow("setItem", false)]
    [DataRow("removeItem", false)]
    [DataRow("getItem", true)]
    [DataRow("setItem", true)]
    [DataRow("removeItem", true)]
    public async Task InteropFailure_IsPropagatedWithOriginalCause(string operation, bool canceled)
    {
        Exception failure = canceled ? new TaskCanceledException("Synthetic interop timeout.") :
            new JSException("Synthetic browser storage failure.");
        var runtime = new FailingRuntime(failure);
        var storage = new BrowserStorageService(runtime);

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () =>
        {
            switch (operation)
            {
                case "getItem":
                    _ = await storage.GetAsync<string>("key");
                    break;
                case "setItem":
                    await storage.SetAsync("key", "value");
                    break;
                case "removeItem":
                    await storage.RemoveAsync("key");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }
        });

        Assert.AreSame(failure, exception.InnerException);
        Assert.AreEqual("svgEditorStorage." + operation, runtime.InvokedIdentifier);
    }
}
