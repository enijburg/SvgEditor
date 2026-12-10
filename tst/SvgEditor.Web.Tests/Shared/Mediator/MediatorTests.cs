using Microsoft.Extensions.DependencyInjection;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Tests.Shared.Mediator;

[TestClass]
public sealed class MediatorTests
{
    private sealed record TestRequest(int Value) : IRequest<int>;

    private sealed class TestHandler : IRequestHandler<TestRequest, int>
    {
        public Task<int> Handle(TestRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(request.Value * 2);
    }

    private sealed record RejectRequest(bool FaultedTask) : IRequest<int>;

    private sealed class RejectHandler : IRequestHandler<RejectRequest, int>
    {
        public Task<int> Handle(RejectRequest request, CancellationToken cancellationToken = default)
        {
            var error = new System.Xml.XmlException("SVG rejected.");
            if (request.FaultedTask)
                return Task.FromException<int>(error);
            throw error;
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Send_PreservesHandlerExceptionType(bool faultedTask)
    {
        var services = new ServiceCollection();
        services.AddScoped<IRequestHandler<RejectRequest, int>, RejectHandler>();
        services.AddScoped<IMediator, SvgEditor.Web.Shared.Mediator.Mediator>();
        using var provider = services.BuildServiceProvider();
        var mediator = provider.GetRequiredService<IMediator>();

        var error = await Assert.ThrowsExactlyAsync<System.Xml.XmlException>(
            async () => await mediator.Send(new RejectRequest(faultedTask)));

        Assert.AreEqual("SVG rejected.", error.Message);
    }

    [TestMethod]
    public async Task Send_DispatchesToRegisteredHandler()
    {
        var services = new ServiceCollection();
        services.AddScoped<IRequestHandler<TestRequest, int>, TestHandler>();
        services.AddScoped<IMediator, SvgEditor.Web.Shared.Mediator.Mediator>();
        var provider = services.BuildServiceProvider();
        var mediator = provider.GetService<IMediator>()!;

        var result = await mediator.Send(new TestRequest(5));

        Assert.AreEqual(10, result);
    }

    [TestMethod]
    public async Task Send_ThrowsWhenNoHandlerRegistered()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMediator, SvgEditor.Web.Shared.Mediator.Mediator>();
        var provider = services.BuildServiceProvider();
        var mediator = provider.GetService<IMediator>()!;

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => mediator.Send(new TestRequest(1)));
    }
}
