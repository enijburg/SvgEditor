using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using SvgEditor.Api.Contracts;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Features.History.Models;
using SvgEditor.Web.Features.IO.ImportSvg;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Tests.Architecture;

[TestClass]
public sealed class ArchitectureBoundaryTests
{
    [TestMethod]
    public void ModelApplicationAndContracts_AreOwnedBySeparateAssemblies()
    {
        Assert.AreEqual("SvgEditor.Core", typeof(SvgDocument).Assembly.GetName().Name);
        Assert.AreEqual("SvgEditor.Core", typeof(SvgRect).Assembly.GetName().Name);
        Assert.AreEqual("SvgEditor.Application", typeof(EditorState).Assembly.GetName().Name);
        Assert.AreEqual("SvgEditor.Application", typeof(ImportSvgHandler).Assembly.GetName().Name);
        Assert.AreEqual("SvgEditor.Application", typeof(HistoryStack).Assembly.GetName().Name);
        Assert.AreEqual("SvgEditor.Application", typeof(CopilotCommandApplier).Assembly.GetName().Name);
        Assert.AreEqual("SvgEditor.Contracts", typeof(SvgCommand).Assembly.GetName().Name);
        Assert.AreEqual("SvgEditor.Web", typeof(CopilotApiClient).Assembly.GetName().Name);
    }

    [TestMethod]
    public void CoreAndContracts_DoNotReferenceOtherSvgEditorAssemblies()
    {
        Assert.IsEmpty(ProjectReferences(typeof(SvgDocument).Assembly));
        Assert.IsEmpty(ProjectReferences(typeof(SvgCommand).Assembly));
    }

    [TestMethod]
    public void Application_ReferencesOnlyCoreAndContracts()
    {
        var references = ProjectReferences(typeof(EditorState).Assembly);
        Assert.HasCount(2, references);
        Assert.Contains("SvgEditor.Core", references);
        Assert.Contains("SvgEditor.Contracts", references);
    }

    [TestMethod]
    public void PureLibraries_DoNotReferenceHostOrCopilotSdkAssemblies()
    {
        Assembly[] assemblies = [typeof(SvgDocument).Assembly, typeof(EditorState).Assembly, typeof(SvgCommand).Assembly];
        foreach (var assembly in assemblies)
        {
            var forbidden = assembly.GetReferencedAssemblies().Where(reference =>
                reference.Name?.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) == true ||
                reference.Name?.StartsWith("Microsoft.JSInterop", StringComparison.Ordinal) == true ||
                reference.Name?.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) == true ||
                reference.Name?.StartsWith("Aspire.", StringComparison.Ordinal) == true ||
                reference.Name?.StartsWith("GitHub.Copilot", StringComparison.Ordinal) == true);
            Assert.IsEmpty(forbidden);
        }
    }

    [TestMethod]
    public async Task HostComposition_RegistersApplicationHandlersAndDispatches()
    {
        var state = new EditorState
        {
            Document = new SvgDocument { Elements = [new SvgRect { Id = "rect", X = 10, Y = 20 }] }
        };
        var services = new ServiceCollection();
        services.AddSingleton(state);
        services.AddSingleton<HistoryStack>();
        services.AddMediator(typeof(EditorState).Assembly);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        await mediator.Send(new UpdateElementCommand("rect", 5, 6));

        var updated = state.Document!.FindById("rect") as SvgRect;
        Assert.IsNotNull(updated);
        Assert.AreEqual(15, updated.X);
        Assert.AreEqual(26, updated.Y);
    }

    private static string[] ProjectReferences(Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .OfType<string>()
            .Where(name => name.StartsWith("SvgEditor.", StringComparison.Ordinal))
            .ToArray();
}
