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
        var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(2));
        var provider = new PhysicalFileProvider(root);
        WebApplication? app = null;
        try
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                ContentRootPath = root,
                WebRootPath = root,
                EnvironmentName = "Production",
                Args = []
            });
            builder.Logging.ClearProviders();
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
            return new BrowserHost(app, certificate, provider);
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
