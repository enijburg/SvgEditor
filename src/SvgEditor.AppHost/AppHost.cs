var builder = DistributedApplication.CreateBuilder(args);

// Aspire 17 project resources are registered by path, not generated Projects
// types or compile-time project references. Preserve the existing resource
// names, launch-profile selection, service reference and startup dependency.
var api = builder.AddDotnetProject("svgeditor-api", "../SvgEditor.Api/SvgEditor.Api.csproj");

builder.AddDotnetProject("svgeditor-web", "../SvgEditor.Web/SvgEditor.Web.csproj")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
