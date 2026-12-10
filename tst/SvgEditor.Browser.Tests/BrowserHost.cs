using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace SvgEditor.Browser.Tests;

/// <summary>Serves only the published browser bundle on an ephemeral loopback HTTPS port.</summary>
internal sealed class BrowserHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly X509Certificate2 _certificate;
    private readonly PhysicalFileProvider _files;

    private BrowserHost(WebApplication app, X509Certificate2 certificate, PhysicalFileProvider files)
    {
        _app = app;
        _certificate = certificate;
        _files = files;
    }

    public string Origin => _app.Urls.Single().TrimEnd('/');

    public static async Task<BrowserHost> StartAsync()
    {
        var webRoot = Environment.GetEnvironmentVariable("SVGEDITOR_BROWSER_WEBROOT");
        if (string.IsNullOrWhiteSpace(webRoot) || !File.Exists(Path.Combine(webRoot, "index.html")))
            throw new InvalidOperationException("Run scripts/Invoke-Validation.ps1 to publish the WebAssembly bundle first.");

        var root = Path.GetFullPath(webRoot);
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));

        using var generated = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(2));
        // Windows Schannel requires an accessible key container for TLS.
        // Import a temporary user key on Windows (without PersistKeySet);
        // keep the private key in memory on other platforms. No certificate
        // is installed into a trust store.
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var pfx = generated.Export(X509ContentType.Pfx, password);
        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadPkcs12(pfx, password,
                OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }
        var provider = new PhysicalFileProvider(root);
        WebApplication? app = null;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = root,
                WebRootPath = root,
                EnvironmentName = "Production",
                Args = []
            });
            builder.Logging.ClearProviders();
            builder.Logging.AddSimpleConsole();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Logging.AddFilter("Microsoft.AspNetCore.Server.Kestrel.Https", LogLevel.Debug);
            builder.WebHost.ConfigureKestrel(options =>
                options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
            app = builder.Build();

            var types = new FileExtensionContentTypeProvider();
            types.Mappings[".wasm"] = "application/wasm";
            types.Mappings[".webcil"] = "application/octet-stream";
            types.Mappings[".dll"] = "application/octet-stream";
            types.Mappings[".dat"] = "application/octet-stream";
            types.Mappings[".mjs"] = "text/javascript";
            types.Mappings[".blat"] = "application/octet-stream";
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = provider, ContentTypeProvider = types });

            await app.StartAsync();
            var host = new BrowserHost(app, certificate, provider);
            await host.ProbeAsync();
            return host;
        }
        catch
        {
            if (app is not null)
                await app.DisposeAsync();
            provider.Dispose();
            certificate.Dispose();
            throw;
        }
    }

    private async Task ProbeAsync()
    {
        // Verify the actual TLS handshake and static file response before
        // starting Chromium. Pin this fixture's certificate, not arbitrary
        // untrusted certificates, and never use a system proxy.
        var expectedHash = _certificate.GetCertHashString(HashAlgorithmName.SHA256);
        using var handler = new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
                certificate is not null &&
                certificate.GetCertHashString(HashAlgorithmName.SHA256) == expectedHash
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            using var response = await client.GetAsync(Origin + "/");
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentType?.MediaType != "text/html")
                throw new InvalidOperationException("The browser test host did not serve its index HTML.");
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"Browser test host HTTPS readiness probe failed at {Origin}.", exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        finally
        {
            _files.Dispose();
            _certificate.Dispose();
        }
    }
}
