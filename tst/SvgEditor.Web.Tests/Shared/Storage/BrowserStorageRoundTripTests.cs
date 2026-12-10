using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Storage;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Shared.Storage;

[TestClass]
public sealed class BrowserStorageRoundTripTests
{
    [TestMethod]
    public async Task StorageRoundTrip_PreservesTypedDocumentAndDistinguishesMissingKey()
    {
        var values = new Dictionary<string, string>();
        var runtime = new ScriptedJsRuntime
        {
            Handler = call =>
            {
                var key = (string)call.Arguments[0]!;
                switch (call.Identifier)
                {
                    case "svgEditorStorage.getItem":
                        return Task.FromResult<object?>(values.GetValueOrDefault(key));
                    case "svgEditorStorage.setItem":
                        values[key] = (string)call.Arguments[1]!;
                        return Task.FromResult<object?>(null);
                    case "svgEditorStorage.removeItem":
                        values.Remove(key);
                        return Task.FromResult<object?>(null);
                    default:
                        throw new InvalidOperationException("Unexpected storage operation.");
                }
            }
        };
        var storage = new BrowserStorageService(runtime);
        var source = new SvgDocument
        {
            Width = 400, Height = 300, ViewBox = "0 0 400 300",
            Elements = [new SvgGroup { Children = [new SvgText { Id = "label", Content = "A & B" }] }]
        };
        Assert.IsNull(await storage.GetAsync<SvgDocument>(StorageKeys.ActiveDocument));
        await storage.SetAsync(StorageKeys.ActiveDocument, source);
        var restored = await storage.GetAsync<SvgDocument>(StorageKeys.ActiveDocument);
        Assert.IsNotNull(restored);
        Assert.AreNotSame(source, restored);
        Assert.IsTrue(source.ContentEquals(restored));
        await storage.RemoveAsync(StorageKeys.ActiveDocument);
        Assert.IsNull(await storage.GetAsync<SvgDocument>(StorageKeys.ActiveDocument));
        Assert.IsEmpty(values);
        CollectionAssert.AreEqual(new[] { "getItem", "setItem", "getItem", "removeItem", "getItem" }
            .Select(name => "svgEditorStorage." + name).ToArray(),
            runtime.Calls.Select(call => call.Identifier).ToArray());
    }
}
