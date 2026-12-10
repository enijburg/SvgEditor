using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace SvgEditor.Browser.Tests;

[TestClass]
public sealed class EditorBrowserTests(TestContext testContext)
{
    private const float Timeout = 45_000;
    private const string Canvas = "#canvas-svg";
    private const string ReadyCanvas = "#canvas-svg[data-editor-ready='true']";
    private const string StorageKey = "svgeditor:document";
    private const string FakeApi = "https://localhost:7079";
    private static readonly string FakeCredential = new('A', 64);
    private static readonly string FakePlanId = new('B', 64);

    private const string BasicSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="400" height="300" viewBox="0 0 400 300">
          <rect data-element-id="a" x="30" y="40" width="60" height="40" fill="#ff0000"/>
          <rect data-element-id="b" x="150" y="40" width="60" height="40" fill="#008000"/>
          <text data-element-id="text" x="30" y="150" fill="#000000">Editable text</text>
        </svg>
        """;

    private static BrowserHost _host = null!;
    private static IPlaywright _playwright = null!;
    private static IBrowser _browser = null!;
    private IBrowserContext? _context;
    private IPage? _page;
    private bool _mockCopilot;
    private readonly ConcurrentQueue<string> _errors = new();
    private readonly ConcurrentQueue<string> _externalRequests = new();
    private readonly ConcurrentQueue<string> _planRequests = new();
    private readonly ConcurrentQueue<string> _applyRequests = new();
    private IPage Page => _page ?? throw new InvalidOperationException("Browser page not initialized.");

    [ClassInitialize]
    public static async Task StartBrowser(TestContext _)
    {
        _host = await BrowserHost.StartAsync();
        try
        {
            _playwright = await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        }
        catch
        {
            _playwright?.Dispose();
            await _host.DisposeAsync();
            throw;
        }
    }

    [ClassCleanup]
    public static async Task StopBrowser()
    {
        try
        {
            if (_browser is not null)
                await _browser.CloseAsync();
        }
        finally
        {
            _playwright?.Dispose();
            if (_host is not null)
                await _host.DisposeAsync();
        }
    }

    [TestInitialize]
    public async Task Initialize()
    {
        _context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 },
            AcceptDownloads = true,
            // Only the ephemeral loopback test host uses a self-signed certificate.
            IgnoreHTTPSErrors = true,
            ServiceWorkers = ServiceWorkerPolicy.Block
        });
        _context.SetDefaultTimeout(Timeout);
        _context.SetDefaultNavigationTimeout(Timeout);
        await _context.RouteAsync("**/*", RouteRequestAsync);
        await _context.Tracing.StartAsync(new TracingStartOptions
        {
            Screenshots = true, Snapshots = true, Sources = true
        });
        _page = await _context.NewPageAsync();
        Page.PageError += (_, error) => _errors.Enqueue(error);
        Page.Console += (_, message) =>
        {
            if (message.Type == "error")
                _errors.Enqueue(message.Text);
        };
        await Page.GotoAsync(_host.Origin + "/", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Page.Locator(".empty-state").WaitForAsync();
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        if (_context is null)
            return;

        var directory = Environment.GetEnvironmentVariable("SVGEDITOR_BROWSER_ARTIFACTS") ??
            Path.Combine(testContext.TestRunDirectory ?? Path.GetTempPath(), "browser");
        var name = testContext.TestName ?? "browser-test";
        var safeName = string.Concat(name.Select(character => char.IsAsciiLetterOrDigit(character) ? character : '-'));
        directory = Path.Combine(directory, safeName + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(directory);
        try
        {
            if (_page is not null && !Page.IsClosed)
                await Page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(directory, "screen.png"), Timeout = 10_000 });
            await _context.Tracing.StopAsync(new TracingStopOptions { Path = Path.Combine(directory, "trace.zip") });
        }
        finally
        {
            await File.WriteAllLinesAsync(Path.Combine(directory, "browser-errors.txt"), _errors);
            await File.WriteAllLinesAsync(Path.Combine(directory, "external-requests.txt"), _externalRequests);
            await _context.CloseAsync();
        }

        Assert.IsEmpty(_errors, "Unexpected browser errors; inspect browser-errors.txt and trace.zip.");
        Assert.IsEmpty(_externalRequests, "The editor attempted to reach an unapproved network destination.");
    }

    private async Task RouteRequestAsync(IRoute route)
    {
        var request = route.Request;
        var origin = new Uri(request.Url).GetLeftPart(UriPartial.Authority);
        if (origin == _host.Origin)
        {
            await route.ContinueAsync();
            return;
        }

        if (_mockCopilot && origin == FakeApi && new Uri(request.Url).AbsolutePath is "/api/copilot/plan" or "/api/copilot/apply")
        {
            var headers = new Dictionary<string, string>
            {
                ["Access-Control-Allow-Origin"] = _host.Origin,
                ["Access-Control-Allow-Methods"] = "POST, OPTIONS",
                ["Access-Control-Allow-Headers"] = "authorization, content-type",
                ["Cache-Control"] = "no-store"
            };
            if (request.Method == "OPTIONS")
            {
                await route.FulfillAsync(new RouteFulfillOptions { Status = 204, Headers = headers });
                return;
            }

            var requestHeaders = await request.AllHeadersAsync();
            if (request.Method != "POST" || !requestHeaders.TryGetValue("authorization", out var credential) ||
                credential != "Bearer " + FakeCredential)
            {
                _errors.Enqueue("Synthetic Copilot request did not use the expected operator credential.");
                await route.FulfillAsync(new RouteFulfillOptions { Status = 401, Headers = headers });
                return;
            }

            var isPlan = request.Url.EndsWith("/plan", StringComparison.Ordinal);
            if (isPlan)
                _planRequests.Enqueue(request.PostData ?? "");
            else
                _applyRequests.Enqueue(request.PostData ?? "");

            var body = isPlan
                ? JsonSerializer.Serialize(new
                {
                    planId = FakePlanId, summary = "Set fill of a to #0000ff.",
                    commands = new[] { new { type = "SetFill", elementId = "a", fill = "#0000ff" } },
                    validation = new { isValid = true, issues = Array.Empty<string>() }
                })
                : """{"success":true,"message":"Approved for local application.","appliedCommands":0}""";
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200, ContentType = "application/json", Headers = headers, Body = body
            });
            return;
        }

        _externalRequests.Enqueue(request.Url);
        await route.AbortAsync();
    }

    private ILocator Element(string id) => Page.Locator($"{Canvas} [data-element-id='{id}']");
    private ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    private async Task OpenAsync(string svg, bool expectCanvas = true)
    {
        var chooser = await Page.RunAndWaitForFileChooserAsync(() => Button("Open").ClickAsync());
        await Page.Locator(".toolbar[aria-busy='true']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
        await chooser.SetFilesAsync(new FilePayload { Name = "fixture.svg", MimeType = "image/svg+xml", Buffer = Encoding.UTF8.GetBytes(svg) });
        await Page.Locator(".toolbar[aria-busy='false']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
        if (expectCanvas)
            await WaitForInputIdleAsync();
    }

    private async Task WaitForInputIdleAsync() =>
        await Page.Locator(ReadyCanvas + "[aria-busy='false']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });

    private static void AcceptDialog(object? sender, IDialog dialog) => _ = dialog.AcceptAsync();

    private async Task<string> DownloadAsync()
    {
        var download = await Page.RunAndWaitForDownloadAsync(() => Button("Save").ClickAsync());
        Assert.AreEqual("export.svg", download.SuggestedFilename);
        var path = await download.PathAsync();
        Assert.IsNotNull(path);
        return await File.ReadAllTextAsync(path);
    }

    private async Task WaitAttributeAsync(string selector, string attribute, string value)
    {
        await Page.WaitForFunctionAsync(
            "({selector,attribute,value}) => document.querySelector(selector)?.getAttribute(attribute) === value",
            new { selector, attribute, value });
    }

    private async Task WaitNumberAsync(string selector, string attribute, double expected, double tolerance = 1.5)
    {
        await Page.WaitForFunctionAsync(
            """
            ({selector,attribute,expected,tolerance}) => {
                const value = document.querySelector(selector)?.getAttribute(attribute);
                return value != null && Math.abs(Number(value) - expected) <= tolerance;
            }
            """, new { selector, attribute, expected, tolerance });
    }

    private async Task<double[]> ScreenPointAsync(double x, double y) =>
        await Page.Locator(Canvas).EvaluateAsync<double[]>(
            "(svg,p) => {const a=new DOMPoint(p.x,p.y).matrixTransform(svg.getScreenCTM());return [a.x,a.y];}",
            new { x, y });

    private async Task DragAsync(double x, double y, double targetX, double targetY)
    {
        var from = await ScreenPointAsync(x, y);
        var to = await ScreenPointAsync(targetX, targetY);
        await Page.Mouse.MoveAsync((float)from[0], (float)from[1]);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync((float)to[0], (float)to[1], new MouseMoveOptions { Steps = 12 });
        await Page.Mouse.UpAsync();
        await WaitForInputIdleAsync();
    }

    private async Task ClickAtAsync(double x, double y)
    {
        var point = await ScreenPointAsync(x, y);
        await Page.Mouse.ClickAsync((float)point[0], (float)point[1]);
        await WaitForInputIdleAsync();
    }

    private async Task WaitForNoDocumentAsync()
    {
        await Page.Locator(".empty-state").WaitForAsync();
        Assert.IsTrue(await Button("Save").IsDisabledAsync());
    }

    [TestMethod]
    public async Task Startup_EditorWorksWithoutCopilotCredential()
    {
        await WaitForNoDocumentAsync();
        Assert.IsTrue(await Button("Undo").IsDisabledAsync());
        Assert.IsTrue(await Button("Redo").IsDisabledAsync());
        Assert.IsTrue(await Button("Send").IsDisabledAsync());
        await OpenAsync(BasicSvg);
        Assert.IsTrue(await Element("a").IsVisibleAsync());
        Assert.IsTrue(await Button("Save").IsEnabledAsync());
        Assert.IsTrue(await Button("Send").IsDisabledAsync());
    }

    [TestMethod]
    public async Task ImportExport_RichTextNamespacesAndCommentsSurvive()
    {
        const string input = """
            <!--before-->
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:m="urn:test" width="400" height="300" viewBox="0 0 400 300">
              <g data-element-id="group"><!--nested--><rect data-element-id="a" x="30" y="40" width="60" height="40" fill="#ff0000"/></g>
              <text data-element-id="rich" x="30" y="150">alpha <tspan fill="red">beta</tspan> gamma</text>
              <m:payload><m:item>retained</m:item></m:payload>
            </svg><!--after-->
            """;
        await OpenAsync(input);
        Assert.AreEqual("alpha beta gamma", await Page.Locator(Canvas + " text").TextContentAsync());
        await Page.Locator(".toolbar [role='alert']").WaitForAsync();
        Page.Dialog += AcceptDialog;
        var output = await DownloadAsync();
        Page.Dialog -= AcceptDialog;
        var xml = System.Xml.Linq.XDocument.Parse(output);
        Assert.AreEqual("retained", xml.Descendants(System.Xml.Linq.XName.Get("item", "urn:test")).Single().Value);
        Assert.Contains("<!--nested-->", output);
        Assert.Contains("<!--before-->", output);
        Assert.Contains("<!--after-->", output);
        await OpenAsync(output);
        Assert.AreEqual("alpha beta gamma", await Page.Locator(Canvas + " text").TextContentAsync());
        Assert.IsTrue(await Element("a").IsVisibleAsync());
    }

    [TestMethod]
    public async Task SelectingAnElement_DoesNotMoveGeometryOrCreateHistory()
    {
        await OpenAsync(BasicSvg);
        await ClickAtAsync(60, 60);
        await Page.Locator(Canvas + " [data-resize-handle='se']").WaitForAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 30, 0.001);
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "y", 40, 0.001);
        Assert.IsTrue(await Button("Undo").IsDisabledAsync());
    }

    [TestMethod]
    public async Task DragResizeUndoRedo_UsesOneHistoryEntryPerGesture()
    {
        await OpenAsync(BasicSvg);
        await DragAsync(60, 60, 85, 75);
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 55);
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "y", 55);
        await Button("Undo").ClickAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 30, 0.001);
        Assert.IsTrue(await Button("Undo").IsDisabledAsync());
        await Button("Redo").ClickAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 55);
        await Page.Locator(Canvas + " [data-resize-handle='se']").WaitForAsync();
        var handle = await Page.Locator(Canvas + " [data-resize-handle='se']").BoundingBoxAsync();
        Assert.IsNotNull(handle);
        var start = await ScreenPointAsync(0, 0);
        var end = await ScreenPointAsync(25, 15);
        var x = handle.X + handle.Width / 2;
        var y = handle.Y + handle.Height / 2;
        await Page.Mouse.MoveAsync(x, y);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(x + (float)(end[0] - start[0]), y + (float)(end[1] - start[1]), new MouseMoveOptions { Steps = 10 });
        await Page.Mouse.UpAsync();
        await WaitForInputIdleAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "width", 85);
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "height", 55);
        await Button("Undo").ClickAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "width", 60, 0.001);
        await Button("Undo").ClickAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 30, 0.001);
        Assert.IsTrue(await Button("Undo").IsDisabledAsync());
    }

    [TestMethod]
    public async Task FenceSelection_KeyboardMoveDeleteAndUndoAffectBothElements()
    {
        await OpenAsync(BasicSvg);
        await DragAsync(15, 20, 230, 100);
        await Page.Locator(Canvas + " [data-resize-handle='se']").WaitForAsync();
        await Page.Keyboard.PressAsync("ArrowRight");
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 31, 0.001);
        await WaitNumberAsync(Canvas + " [data-element-id='b']", "x", 151, 0.001);
        await Page.Keyboard.PressAsync("Delete");
        await Element("a").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached });
        await Element("b").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached });
        Assert.IsTrue(await Element("text").IsVisibleAsync());
        await Button("Undo").ClickAsync();
        await Element("a").WaitForAsync();
        await Element("b").WaitForAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 31, 0.001);
    }

    [TestMethod]
    public async Task StyleAndAutosave_ReloadRestoresLatestCommittedDocument()
    {
        await OpenAsync(BasicSvg);
        await ClickAtAsync(60, 60);
        var input = Page.Locator(".toolbar input[type='color']");
        await input.WaitForAsync();
        await input.FillAsync("#123456");
        await WaitAttributeAsync(Canvas + " [data-element-id='a']", "fill", "#123456");
        await Page.Keyboard.PressAsync("Tab");
        await DragAsync(60, 60, 80, 60);
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 50);
        await Page.WaitForFunctionAsync(
            """
            key => {
              const raw = localStorage.getItem(key);
              if (!raw) return false;
              const a = JSON.parse(raw).Elements.find(element => element.Id === "a");
              return a?.Kind === "rect" && a.Attributes.fill === "#123456" && Math.abs(Number(a.Attributes.x)-50)<1.5;
            }
            """, StorageKey);
        await Page.ReloadAsync();
        await Page.Locator(ReadyCanvas).WaitForAsync();
        await WaitAttributeAsync(Canvas + " [data-element-id='a']", "fill", "#123456");
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 50);
        Assert.IsTrue(await Button("Undo").IsDisabledAsync());
    }

    [TestMethod]
    public async Task FailedImport_PreservesCurrentDocumentAndUndoHistory()
    {
        await OpenAsync(BasicSvg);
        await DragAsync(60, 60, 80, 60);
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 50);
        await OpenAsync("<!DOCTYPE svg [<!ENTITY x 'test'>]><svg>&x;</svg>", expectCanvas: false);
        await Page.Locator(".toolbar [role='alert']").WaitForAsync();
        Assert.Contains("Unable to open", await Page.Locator(".toolbar [role='alert']").InnerTextAsync());
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 50);
        await Button("Undo").ClickAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 30, 0.001);
    }

    [TestMethod]
    public async Task InvalidStoredDocument_IsReportedWithoutOverwritingRecoveryData()
    {
        const string invalid = """{"Elements":[{"Id":"legacy","Tag":"g","Attributes":{}}]}""";
        await Page.EvaluateAsync("({key,value}) => localStorage.setItem(key,value)", new { key = StorageKey, value = invalid });
        await Page.ReloadAsync();
        await Page.Locator(".canvas-area [role='alert']").WaitForAsync();
        Assert.Contains("Unable to restore", await Page.Locator(".canvas-area [role='alert']").InnerTextAsync());
        Assert.AreEqual(invalid, await Page.EvaluateAsync<string>("key=>localStorage.getItem(key)", StorageKey));
        await WaitForNoDocumentAsync();
    }

    [TestMethod]
    public async Task RestrictedSvg_DoesNotExecuteOrRequestExternalResources()
    {
        const string input = """
            <svg xmlns="http://www.w3.org/2000/svg" width="400" height="300" viewBox="0 0 400 300" onload="window.__svgExecuted=true">
              <script>window.__svgExecuted=true;</script>
              <style>@import url('https://svg-editor-invalid.example/style.css');</style>
              <foreignObject width="100" height="100"><div xmlns="http://www.w3.org/1999/xhtml"><img src="https://svg-editor-invalid.example/pixel.png"/></div></foreignObject>
              <rect data-element-id="a" x="30" y="40" width="60" height="40" fill="#ff0000" onclick="window.__svgExecuted=true"/>
              <image data-element-id="image" x="150" y="40" width="40" height="40" href="https://svg-editor-invalid.example/image.png"/>
              <defs><linearGradient id="gradient"><stop offset="0" stop-color="red"/><stop offset="1" stop-color="blue"/></linearGradient></defs>
              <rect data-element-id="gradient-box" x="30" y="120" width="60" height="40" fill="url(#gradient)"/>
            </svg>
            """;
        await OpenAsync(input);
        await Page.Locator(".toolbar [role='alert']").WaitForAsync();
        Assert.AreEqual(0, await Page.Locator(Canvas + " script, " + Canvas + " foreignObject, " + Canvas + " style, " + Canvas + " [onclick], " + Canvas + " [onload]").CountAsync());
        Assert.IsNull(await Element("image").GetAttributeAsync("href"));
        await WaitAttributeAsync(Canvas + " [data-element-id='gradient-box']", "fill", "url(#svg-editor-document-gradient)");
        Assert.AreEqual(1, await Page.Locator(Canvas + " #svg-editor-document-gradient").CountAsync());
        await ClickAtAsync(60, 60);
        await Page.Locator(Canvas + " [data-resize-handle='se']").WaitForAsync();
        Assert.IsFalse(await Page.EvaluateAsync<bool>("() => Boolean(window.__svgExecuted)"));
        Assert.IsEmpty(_externalRequests);

        var confirmation = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<IDialog> reject = async (_, dialog) =>
        {
            try
            {
                var message = dialog.Message;
                await dialog.DismissAsync();
                confirmation.TrySetResult(message);
            }
            catch (Exception exception)
            {
                confirmation.TrySetException(exception);
            }
        };
        Page.Dialog += reject;
        try
        {
            await Button("Save").ClickAsync();
            Assert.Contains("restricted", await confirmation.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally
        {
            Page.Dialog -= reject;
        }
        Page.Dialog += AcceptDialog;
        var output = await DownloadAsync();
        Page.Dialog -= AcceptDialog;
        // Raw source is intentionally retained only on explicit export.
        Assert.Contains("window.__svgExecuted", output);
        Assert.Contains("https://svg-editor-invalid.example/image.png", output);
    }

    [TestMethod]
    public async Task CanvasInteropInitializationFailure_CanRetryWithoutLosingDocument()
    {
        await Page.EvaluateAsync("""
            () => {
                const canvas = window.svgEditorCanvas;
                const initialize = canvas.initCanvas;
                // Blazor caches resolved functions. Keep the same wrapper
                // and forward later invocations rather than replacing it.
                window.__canvasInitAttempts = 0;
                canvas.initCanvas = (...args) => {
                    if (++window.__canvasInitAttempts === 1)
                        throw new Error("Synthetic canvas initialization failure");
                    return Reflect.apply(initialize, canvas, args);
                };
            }
            """);
        await OpenAsync(BasicSvg, expectCanvas: false);
        var alert = Page.Locator(".canvas-area [role='alert']");
        await alert.WaitForAsync();
        Assert.Contains("Unable to initialize canvas interaction", await alert.InnerTextAsync());
        Assert.IsTrue(await Element("a").IsVisibleAsync());
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("() => window.__canvasInitAttempts"));

        await Button("Retry canvas interaction").ClickAsync();
        await WaitForInputIdleAsync();
        await alert.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached });
        Assert.AreEqual(2, await Page.EvaluateAsync<int>("() => window.__canvasInitAttempts"));
        await DragAsync(60, 60, 80, 60);
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 50);
        await Button("Undo").ClickAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 30, 0.001);
    }

    [TestMethod]
    public async Task RestrictedExportConfirmationFailure_PreventsDownloadAndAllowsRetry()
    {
        var input = BasicSvg.Replace("<rect data-element-id=", "<rect onclick=\"void(0)\" data-element-id=",
            StringComparison.Ordinal);
        await OpenAsync(input);
        await Page.Locator(".toolbar [role='alert']").WaitForAsync();
        await Page.EvaluateAsync("""
            () => {
                const file = window.svgEditorFile;
                const confirm = file.confirmSourceExport;
                window.__exportConfirmationAttempts = 0;
                file.confirmSourceExport = (...args) => {
                    if (++window.__exportConfirmationAttempts === 1)
                        throw new Error("Synthetic confirmation failure");
                    return Reflect.apply(confirm, file, args);
                };
            }
            """);
        var downloads = 0;
        Page.Download += (_, _) => Interlocked.Increment(ref downloads);
        await Button("Save").ClickAsync();
        await Page.WaitForFunctionAsync("""
            () => document.querySelector(".toolbar [role='alert']")?.textContent.includes("Unable to export the SVG")
            """);
        Assert.AreEqual(0, Volatile.Read(ref downloads));
        Assert.IsTrue(await Element("a").IsVisibleAsync());
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("() => window.__exportConfirmationAttempts"));

        Page.Dialog += AcceptDialog;
        try
        {
            var output = await DownloadAsync();
            Assert.Contains("onclick=", output);
            Assert.AreEqual(2, await Page.EvaluateAsync<int>("() => window.__exportConfirmationAttempts"));
        }
        finally
        {
            Page.Dialog -= AcceptDialog;
        }
    }

    [TestMethod]
    public async Task PersistentConnector_ReroutesWithEndpointAndRestoresOnUndo()
    {
        const string input = """
            <svg xmlns="http://www.w3.org/2000/svg" width="400" height="300" viewBox="0 0 400 300">
              <rect data-element-id="a" x="10" y="20" width="40" height="20" fill="#ff0000"/>
              <rect data-element-id="b" x="150" y="20" width="40" height="20" fill="#008000"/>
              <path data-element-id="connector" d="M 0 0 L 1 1" stroke="#222222" fill="none"
                data-svg-editor-connector="1" data-svg-editor-source-id="a" data-svg-editor-target-id="b"
                data-svg-editor-source-anchor="right" data-svg-editor-target-anchor="left" data-svg-editor-routing="straight"/>
              <text data-element-id="label" data-line-id="connector" data-svg-editor-connector-label="1"
                data-svg-editor-label-position="0.5" data-svg-editor-label-offset="-8" fill="#000000">Link</text>
            </svg>
            """;
        await OpenAsync(input);
        var path = Canvas + " path[data-element-id='connector'][stroke='#222222']";
        await WaitAttributeAsync(path, "d", "M 50 30 L 150 30");
        await WaitNumberAsync(Canvas + " [data-element-id='label']", "x", 100, 0.001);
        await DragAsync(170, 30, 220, 30);
        await WaitNumberAsync(Canvas + " [data-element-id='b']", "x", 200);
        await WaitNumberAsync(Canvas + " [data-element-id='label']", "x", 125);
        var changed = await Page.Locator(path).GetAttributeAsync("d");
        Assert.AreNotEqual("M 50 30 L 150 30", changed);
        await Button("Undo").ClickAsync();
        await WaitAttributeAsync(path, "d", "M 50 30 L 150 30");
        await WaitNumberAsync(Canvas + " [data-element-id='label']", "x", 100, 0.001);
    }

    private async Task OpenInspectorAsync()
    {
        await Button("Layers & style").ClickAsync();
        await Page.Locator(".inspector").WaitForAsync();
    }

    private ILocator LayerRow(string id) => Page.Locator($".inspector [data-layer-row='{id}']");

    private async Task SelectRowAsync(string id, bool multiple = false)
    {
        await LayerRow(id).Locator(".element-select").ClickAsync(new LocatorClickOptions
        {
            Modifiers = multiple ? [KeyboardModifier.Control] : []
        });
        await Page.WaitForFunctionAsync(
            "id => document.querySelector('.inspector [data-layer-row=\"' + id + '\"] .element-select')?.getAttribute('aria-pressed') === 'true'", id);
    }

    [TestMethod]
    public async Task BlankDocument_InsertRotateAndStyleAreUndoable()
    {
        await Button("New").ClickAsync();
        await Page.GetByLabel("Canvas width", new() { Exact = true }).FillAsync("400");
        await Page.GetByLabel("Canvas height", new() { Exact = true }).FillAsync("300");
        await Button("Create blank document").ClickAsync();
        await WaitForInputIdleAsync();
        await Page.Locator(".inspector").WaitForAsync();
        Assert.AreEqual("0 0 400 300", await Page.Locator(Canvas).GetAttributeAsync("viewBox"));

        await Button("Add shape").ClickAsync();
        var rectangle = Page.Locator(Canvas + " > rect[data-element-id]");
        await rectangle.WaitForAsync();
        var id = await rectangle.GetAttributeAsync("data-element-id");
        Assert.IsNotNull(id);
        await WaitAttributeAsync(Canvas + " > rect[data-element-id]", "width", "120");
        await Button("Rotate selection").ClickAsync();
        await Page.WaitForFunctionAsync("""
            () => {
                const shape = document.querySelector('#canvas-svg > rect[data-element-id]');
                if (!shape?.hasAttribute('transform')) return false;
                const m = shape.transform.baseVal.consolidate().matrix;
                return Math.abs(m.a) < 0.00001 && Math.abs(m.b - 1) < 0.00001;
            }
            """);
        await Button("Undo").ClickAsync();
        await Page.WaitForFunctionAsync("() => !document.querySelector('#canvas-svg > rect[data-element-id]')?.hasAttribute('transform')");
        await SelectRowAsync(id);
        var opacity = Page.GetByLabel("Opacity", new() { Exact = true });
        await opacity.FillAsync("0.5");
        await opacity.PressAsync("Tab");
        await WaitAttributeAsync(Canvas + " > rect[data-element-id]", "opacity", "0.5");
        var strokeWidth = Page.GetByLabel("Stroke width", new() { Exact = true });
        await strokeWidth.FillAsync("5");
        await strokeWidth.PressAsync("Tab");
        await WaitAttributeAsync(Canvas + " > rect[data-element-id]", "stroke-width", "5");

        await Page.Locator("#shape-kind").SelectOptionAsync("Text");
        await Page.Locator("#new-text").FillAsync("A label");
        await Button("Add shape").ClickAsync();
        var text = Page.Locator(Canvas + " > text[data-element-id]");
        await text.WaitForAsync();
        Assert.AreEqual("A label", await text.TextContentAsync());
        var fontSize = Page.GetByLabel("Font size", new() { Exact = true });
        await fontSize.FillAsync("24");
        await fontSize.PressAsync("Tab");
        await WaitAttributeAsync(Canvas + " > text[data-element-id]", "font-size", "24");
        var content = Page.GetByLabel("Text content", new() { Exact = true });
        await content.FillAsync("Updated label");
        await content.PressAsync("Tab");
        await Page.WaitForFunctionAsync("() => document.querySelector('#canvas-svg > text[data-element-id]')?.textContent === 'Updated label'");
        await Button("Undo").ClickAsync();
        await Page.WaitForFunctionAsync("() => document.querySelector('#canvas-svg > text[data-element-id]')?.textContent === 'A label'");
    }

    [TestMethod]
    public async Task Layers_GroupLockHideAndExportPreserveDocument()
    {
        await OpenAsync(BasicSvg);
        await OpenInspectorAsync();
        await SelectRowAsync("a");
        await SelectRowAsync("b", multiple: true);
        await Page.Locator("#layer-name").FillAsync("Shapes");
        await Button("Layer from selection").ClickAsync();
        var layer = Page.Locator(Canvas + " > g[data-element-id]");
        await layer.WaitForAsync();
        var layerId = await layer.GetAttributeAsync("data-element-id");
        Assert.IsNotNull(layerId);
        Assert.AreEqual(2, await layer.Locator("rect[data-element-id]").CountAsync());
        var row = LayerRow(layerId);
        await row.GetByRole(AriaRole.Button, new() { Name = "Lock", Exact = true }).ClickAsync();
        await row.GetByRole(AriaRole.Button, new() { Name = "Unlock", Exact = true }).WaitForAsync();
        Assert.IsTrue(await LayerRow("a").Locator(".element-select").IsDisabledAsync());
        await ClickAtAsync(60, 60);
        await Page.Keyboard.PressAsync("ArrowRight");
        await WaitForInputIdleAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 30, 0.001);

        await row.GetByRole(AriaRole.Button, new() { Name = "Hide", Exact = true }).ClickAsync();
        await WaitAttributeAsync(Canvas + " > g[data-element-id]", "display", "none");
        Assert.IsFalse(await Element("a").IsVisibleAsync());
        var exported = await DownloadAsync();
        Assert.Contains("data-svg-editor-layer=\"1\"", exported);
        Assert.Contains("data-svg-editor-layer-name=\"Shapes\"", exported);
        Assert.Contains("data-svg-editor-layer-locked=\"true\"", exported);
        Assert.Contains("display=\"none\"", exported);

        await Button("Undo").ClickAsync();
        await Element("a").WaitForAsync();
        Assert.IsTrue(await LayerRow("a").Locator(".element-select").IsDisabledAsync());
        await row.GetByRole(AriaRole.Button, new() { Name = "Unlock", Exact = true }).ClickAsync();
        await SelectRowAsync("a");
        await DragAsync(60, 60, 80, 60);
        await WaitNumberAsync(Canvas + " [data-element-id='a']", "x", 50);
        await OpenAsync(exported);
        Assert.IsFalse(await Element("a").IsVisibleAsync());
        Assert.IsTrue(await LayerRow("a").Locator(".element-select").IsDisabledAsync());
    }

    [TestMethod]
    public async Task LayerPanel_ReorderingUpdatesActualSvgPaintOrder()
    {
        await OpenAsync(BasicSvg);
        await OpenInspectorAsync();
        await SelectRowAsync("a");
        await Button("Front").ClickAsync();
        await Page.WaitForFunctionAsync("""
            () => Array.from(document.querySelectorAll('#canvas-svg > [data-element-id]'), e => e.getAttribute('data-element-id')).join(',') === 'b,text,a'
            """);
        await Button("Undo").ClickAsync();
        await Page.WaitForFunctionAsync("""
            () => Array.from(document.querySelectorAll('#canvas-svg > [data-element-id]'), e => e.getAttribute('data-element-id')).join(',') === 'a,b,text'
            """);
        await Button("Redo").ClickAsync();
        await Page.WaitForFunctionAsync("""
            () => Array.from(document.querySelectorAll('#canvas-svg > [data-element-id]'), e => e.getAttribute('data-element-id')).join(',') === 'b,text,a'
            """);
    }

    [TestMethod]
    public async Task ConnectorControls_CreateBindAndDetachPersistentLabel()
    {
        await OpenAsync(BasicSvg);
        await OpenInspectorAsync();
        await SelectRowAsync("a");
        await SelectRowAsync("b", multiple: true);
        await Button("Connect selection").ClickAsync();
        var path = Page.Locator(Canvas + " > path[data-element-id][marker-end]");
        await path.WaitForAsync();
        var id = await path.GetAttributeAsync("data-element-id");
        Assert.IsNotNull(id);
        await SelectRowAsync(id);
        await SelectRowAsync("text", multiple: true);
        await Button("Bind label").ClickAsync();
        await WaitAttributeAsync(Canvas + " [data-element-id='text']", "text-anchor", "middle");
        var before = await path.GetAttributeAsync("d");
        await SelectRowAsync("b");
        await Page.Keyboard.PressAsync("ArrowRight");
        await WaitForInputIdleAsync();
        await WaitNumberAsync(Canvas + " [data-element-id='b']", "x", 151, 0.001);
        await Page.WaitForFunctionAsync(
            "before => document.querySelector('#canvas-svg > path[data-element-id][marker-end]')?.getAttribute('d') !== before", before);
        await SelectRowAsync("text");
        await Button("Detach label").ClickAsync();
        await Page.WaitForFunctionAsync("""
            () => Array.from(document.querySelectorAll('.inspector button')).find(b => b.textContent.trim() === 'Detach label')?.disabled === true
            """);
        var exported = await DownloadAsync();
        Assert.Contains("data-svg-editor-connector=\"1\"", exported);
        Assert.DoesNotContain("data-svg-editor-connector-label=", exported);
    }

    private async Task RequestCopilotPlanAsync()
    {
        _mockCopilot = true;
        await OpenAsync(BasicSvg);
        await ClickAtAsync(60, 60);
        await Page.Locator(Canvas + " [data-resize-handle='se']").WaitForAsync();
        await Page.Locator("#copilot-credential").FillAsync(FakeCredential);
        await Page.Locator(".copilot-input").FillAsync("Make the selected rectangle blue");
        await Button("Send").ClickAsync();
        await Page.Locator(".copilot-preview-status").WaitForAsync();
        Assert.Contains("SetFill", await Page.Locator(".copilot-command-details").InnerTextAsync());
        Assert.HasCount(1, _planRequests);
        Assert.IsEmpty(_applyRequests);
        await WaitAttributeAsync(Canvas + " [data-element-id='a']", "fill", "#ff0000");
        Assert.IsTrue(await Button("Undo").IsDisabledAsync());
    }

    [TestMethod]
    public async Task CopilotPreview_ExplicitApprovalCommitsExactlyOneUndoableEdit()
    {
        await RequestCopilotPlanAsync();
        await Page.Locator(".copilot-apply-btn").ClickAsync();
        await WaitAttributeAsync(Canvas + " [data-element-id='a']", "fill", "#0000ff");
        Assert.HasCount(1, _applyRequests);
        using var request = JsonDocument.Parse(_applyRequests.Single());
        Assert.AreEqual(FakePlanId, request.RootElement.GetProperty("planId").GetString());
        Assert.AreEqual("a", request.RootElement.GetProperty("commands")[0].GetProperty("elementId").GetString());
        await Button("Undo").ClickAsync();
        await WaitAttributeAsync(Canvas + " [data-element-id='a']", "fill", "#ff0000");
        Assert.IsTrue(await Button("Undo").IsDisabledAsync());
    }

    [TestMethod]
    public async Task CopilotPreview_SelectionChangeDisablesApproval()
    {
        await RequestCopilotPlanAsync();
        await ClickAtAsync(180, 60);
        await Page.WaitForFunctionAsync("() => document.querySelector('.copilot-apply-btn')?.disabled === true");
        Assert.IsEmpty(_applyRequests);
        await WaitAttributeAsync(Canvas + " [data-element-id='a']", "fill", "#ff0000");
    }
}
