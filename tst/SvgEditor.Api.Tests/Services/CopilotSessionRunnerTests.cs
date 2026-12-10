using GitHub.Copilot.SDK;
using Microsoft.Extensions.AI;
using SvgEditor.Api.Contracts;
using SvgEditor.Api.Services;
using SvgEditor.Api.Tests.Fakes;

namespace SvgEditor.Api.Tests.Services;

[TestClass]
public sealed class CopilotSessionRunnerTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private sealed class TransportClient : ICopilotTransportClient
    {
        public TransportSession Session { get; set; } = new();
        public Func<CancellationToken, Task>? StartOperation { get; set; }
        public Func<CancellationToken, Task<ICopilotTransportSession>>? CreateOperation { get; set; }
        public Exception? StopFailure { get; set; }
        public Exception? DisposeFailure { get; set; }
        public int StartCount { get; private set; }
        public int CreateCount { get; private set; }
        public int StopCount { get; private set; }
        public int DisposeCount { get; private set; }
        public SessionConfig? Configuration { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            StartCount++;
            return StartOperation?.Invoke(cancellationToken) ?? Task.CompletedTask;
        }

        public Task<ICopilotTransportSession> CreateSessionAsync(SessionConfig configuration, CancellationToken cancellationToken)
        {
            Configuration = configuration;
            CreateCount++;
            return CreateOperation?.Invoke(cancellationToken) ?? Task.FromResult<ICopilotTransportSession>(Session);
        }

        public Task StopAsync()
        {
            StopCount++;
            return StopFailure is null ? Task.CompletedTask : Task.FromException(StopFailure);
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return DisposeFailure is null ? ValueTask.CompletedTask : ValueTask.FromException(DisposeFailure);
        }
    }

    private sealed class TransportSession : ICopilotTransportSession
    {
        private Action<SessionEvent>? _handler;
        public Func<TransportSession, CancellationToken, Task>? SendOperation { get; set; }
        public Exception? SubscribeFailure { get; set; }
        public Exception? DisposeFailure { get; set; }
        public string? Prompt { get; private set; }
        public int DisposeCount { get; private set; }
        public int UnsubscribeCount { get; private set; }
        public bool WasSubscribedAtDisposal { get; private set; }

        public IDisposable Subscribe(Action<SessionEvent> handler)
        {
            if (SubscribeFailure is not null)
                throw SubscribeFailure;
            _handler = handler;
            return new Callback(() =>
            {
                _handler = null;
                UnsubscribeCount++;
            });
        }

        public void Emit(SessionEvent evt) => _handler?.Invoke(evt);

        public Task SendAsync(string prompt, CancellationToken cancellationToken)
        {
            Prompt = prompt;
            if (SendOperation is not null)
                return SendOperation(this, cancellationToken);
            Emit(Idle());
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            WasSubscribedAtDisposal = _handler is not null;
            return DisposeFailure is null ? ValueTask.CompletedTask : ValueTask.FromException(DisposeFailure);
        }

        private sealed class Callback(Action action) : IDisposable
        {
            public void Dispose() => action();
        }
    }

    private static List<AIFunction> Tools() => CopilotPlanningService.CreateToolsForTesting(new EditorContext
    {
        DocumentId = "doc", DocumentVersion = "1",
        Canvas = new CanvasSize { Width = 100, Height = 100 },
        Selection = ["a"], Elements = [new ElementSummary { Id = "a", Type = "rect" }]
    }, []);

    private static AssistantMessageEvent Message(string? content) => new()
    {
        Data = new AssistantMessageData { MessageId = "message", Content = content! }
    };

    private static SessionIdleEvent Idle() => new() { Data = new SessionIdleData() };

    private static SessionErrorEvent Error() => new()
    {
        Data = new SessionErrorData { ErrorType = "query", Message = "private runtime details" }
    };

    private static CopilotSessionRunner Runner(TransportClient client, TimeProvider? clock = null) =>
        new(_ => client, clock ?? TimeProvider.System);

    private static Task<string> Run(CopilotSessionRunner runner, CancellationToken cancellationToken = default) =>
        runner.RunAsync("Propose edits only.", "Change fill", Tools(), cancellationToken);

    [TestMethod]
    public async Task DisposeBeforeStartup_DoesNotCreateRuntimeAndRejectsLateCalls()
    {
        var created = 0;
        await using var runner = new CopilotSessionRunner(_ =>
        {
            created++;
            return new TransportClient();
        }, TimeProvider.System);

        await runner.DisposeAsync();
        await runner.DisposeAsync();
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => runner.EnsureStartedAsync(CancellationToken.None));
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => Run(runner));
        Assert.AreEqual(0, created);
    }

    [TestMethod]
    public async Task RunBeforeStartup_RejectsWithoutCreatingClient()
    {
        var client = new TransportClient();
        await using var runner = Runner(client);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Run(runner));
        Assert.AreEqual(0, client.StartCount);
        Assert.AreEqual(0, client.CreateCount);
    }

    [TestMethod]
    public async Task Startup_ReusesClientAndCleansPrivateWorkingDirectory()
    {
        var client = new TransportClient();
        CopilotClientOptions? options = null;
        var created = 0;
        await using var runner = new CopilotSessionRunner(value =>
        {
            options = value;
            created++;
            return client;
        }, TimeProvider.System);

        await runner.EnsureStartedAsync(CancellationToken.None);
        await runner.EnsureStartedAsync(CancellationToken.None);
        Assert.IsNotNull(options);
        Assert.AreEqual("error", options.LogLevel);
        var directory = options.Cwd;
        Assert.IsNotNull(directory);
        Assert.IsTrue(Directory.Exists(directory));
        Assert.StartsWith("svgeditor-copilot-", Path.GetFileName(directory));
        await File.WriteAllTextAsync(Path.Combine(directory, "fixture.txt"), "temporary fixture");
        Assert.AreEqual(1, created);
        Assert.AreEqual(1, client.StartCount);

        await runner.DisposeAsync();
        await runner.DisposeAsync();
        Assert.AreEqual(1, client.StopCount);
        Assert.AreEqual(1, client.DisposeCount);
        Assert.IsFalse(Directory.Exists(directory));
    }

    [TestMethod]
    public async Task Startup_ConcurrentRequestsPublishOnlyOneClient()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new TransportClient
        {
            StartOperation = async token =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            }
        };
        await using var runner = Runner(client);
        var first = runner.EnsureStartedAsync(CancellationToken.None);
        Task second;
        try
        {
            await entered.Task.WaitAsync(Bound);
            second = runner.EnsureStartedAsync(CancellationToken.None);
            Assert.IsFalse(second.IsCompleted);
            Assert.AreEqual(1, client.StartCount);
        }
        finally
        {
            release.TrySetResult();
        }
        await Task.WhenAll(first, second).WaitAsync(Bound);
        Assert.AreEqual(1, client.StartCount);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Startup_FailedCandidateIsDisposedAndLaterRequestCanRetry(bool cleanupFails)
    {
        var failure = new InvalidOperationException("synthetic start failure");
        var bad = new TransportClient
        {
            StartOperation = _ => Task.FromException(failure),
            DisposeFailure = cleanupFails ? new IOException("synthetic cleanup failure") : null
        };
        var good = new TransportClient();
        var clients = new Queue<TransportClient>([bad, good]);
        await using var runner = new CopilotSessionRunner(_ => clients.Dequeue(), TimeProvider.System);
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => runner.EnsureStartedAsync(CancellationToken.None));
        Assert.AreSame(failure, error);
        Assert.AreEqual(1, bad.DisposeCount);
        Assert.AreEqual(0, bad.StopCount);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Run(runner));

        await runner.EnsureStartedAsync(CancellationToken.None);
        Assert.AreEqual("", await Run(runner));
        Assert.AreEqual(1, good.StartCount);
        Assert.AreEqual(1, good.CreateCount);
    }

    [TestMethod]
    public async Task Startup_CanceledBeforeEntryDoesNotCreateRuntime()
    {
        var client = new TransportClient();
        await using var runner = Runner(client);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.EnsureStartedAsync(cts.Token));
        Assert.AreEqual(0, client.StartCount);
    }

    [TestMethod]
    public async Task Startup_CancellationBeforePublicationDisposesCandidate()
    {
        using var cts = new CancellationTokenSource();
        var bad = new TransportClient
        {
            StartOperation = _ =>
            {
                cts.Cancel();
                // Simulate a transport that completes despite the cancellation.
                return Task.CompletedTask;
            }
        };
        var good = new TransportClient();
        var clients = new Queue<TransportClient>([bad, good]);
        await using var runner = new CopilotSessionRunner(_ => clients.Dequeue(), TimeProvider.System);
        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.EnsureStartedAsync(cts.Token));
        Assert.AreEqual(1, bad.DisposeCount);
        await runner.EnsureStartedAsync(CancellationToken.None);
        Assert.AreEqual("", await Run(runner));
        Assert.AreEqual(1, good.StartCount);
    }

    [TestMethod]
    public async Task Run_InvalidToolsRejectedBeforeSessionCreation()
    {
        var client = new TransportClient();
        await using var runner = Runner(client);
        await runner.EnsureStartedAsync(CancellationToken.None);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            runner.RunAsync("Propose edits only.", "Change fill", [], CancellationToken.None));
        Assert.AreEqual(0, client.CreateCount);
    }

    [TestMethod]
    public async Task Run_UsesReviewedConfigurationAndCapturesContentAtFirstIdle()
    {
        var client = new TransportClient
        {
            Session = new TransportSession
            {
                SendOperation = (session, _) =>
                {
                    session.Emit(new SessionEvent());
                    session.Emit(Message("first"));
                    session.Emit(Message("final"));
                    session.Emit(Message(null));
                    session.Emit(Idle());
                    session.Emit(Message("late"));
                    session.Emit(Error());
                    return Task.CompletedTask;
                }
            }
        };
        var clock = new ManualDeadlineClock();
        await using var runner = Runner(client, clock);
        await runner.EnsureStartedAsync(CancellationToken.None);
        Assert.AreEqual("final", await Run(runner));
        Assert.AreEqual(TimeSpan.FromSeconds(30), clock.DueTime);
        Assert.AreEqual("Change fill", client.Session.Prompt);
        var config = client.Configuration;
        Assert.IsNotNull(config);
        Assert.AreEqual("gpt-4.1", config.Model);
        var availableTools = config.AvailableTools;
        Assert.IsNotNull(availableTools);
        Assert.HasCount(9, availableTools);
        var permission = config.OnPermissionRequest;
        Assert.IsNotNull(permission);
        Assert.AreEqual(PermissionRequestResultKind.DeniedByRules, (await permission(default!, default!)).Kind);
        Assert.AreEqual(1, client.Session.UnsubscribeCount);
        Assert.AreEqual(1, client.Session.DisposeCount);
        Assert.IsFalse(client.Session.WasSubscribedAtDisposal);
    }

    [TestMethod]
    public async Task Run_ErrorBeforeIdleFailsWithoutLeakingEventPayload()
    {
        var client = new TransportClient
        {
            Session = new TransportSession
            {
                SendOperation = (session, _) =>
                {
                    session.Emit(Message("partial"));
                    session.Emit(Error());
                    session.Emit(Idle());
                    return Task.CompletedTask;
                }
            }
        };
        await using var runner = Runner(client);
        await runner.EnsureStartedAsync(CancellationToken.None);
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Run(runner));
        Assert.AreEqual("Copilot session error.", error.Message);
        Assert.AreEqual(1, client.Session.DisposeCount);
        Assert.AreEqual(1, client.Session.UnsubscribeCount);
    }

    [TestMethod]
    [DataRow("create")]
    [DataRow("subscribe")]
    [DataRow("send")]
    [DataRow("dispose")]
    public async Task Run_TransportFailureReleasesResourcesAndAllowsNextSession(string boundary)
    {
        var failure = new IOException("synthetic transport failure");
        var session = new TransportSession();
        var client = new TransportClient { Session = session };
        switch (boundary)
        {
            case "create":
                client.CreateOperation = _ => Task.FromException<ICopilotTransportSession>(failure);
                break;
            case "subscribe":
                session.SubscribeFailure = failure;
                break;
            case "send":
                session.SendOperation = (current, _) =>
                {
                    current.Emit(Error());
                    return Task.FromException(failure);
                };
                break;
            case "dispose":
                session.DisposeFailure = failure;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(boundary));
        }

        await using var runner = Runner(client);
        await runner.EnsureStartedAsync(CancellationToken.None);
        var error = await Assert.ThrowsExactlyAsync<IOException>(() => Run(runner));
        Assert.AreSame(failure, error);
        Assert.AreEqual(boundary == "create" ? 0 : 1, session.DisposeCount);
        Assert.AreEqual(boundary is "create" or "subscribe" ? 0 : 1, session.UnsubscribeCount);
        Assert.IsFalse(session.WasSubscribedAtDisposal);

        client.CreateOperation = null;
        client.Session = new TransportSession();
        Assert.AreEqual("", await Run(runner));
        Assert.AreEqual(2, client.CreateCount);
        Assert.AreEqual(1, client.Session.DisposeCount);
    }

    [TestMethod]
    [DataRow("create", false)]
    [DataRow("send", false)]
    [DataRow("wait", false)]
    [DataRow("create", true)]
    [DataRow("send", true)]
    [DataRow("wait", true)]
    public async Task Run_DeadlineOrCallerCancellationDuringEveryBoundary(string boundary, bool callerCancellation)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new ManualDeadlineClock();
        var session = new TransportSession();
        var client = new TransportClient { Session = session };
        if (boundary == "create")
        {
            client.CreateOperation = async token =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return session;
            };
        }
        else
        {
            session.SendOperation = (_, token) =>
            {
                entered.TrySetResult();
                return boundary == "send" ? Task.Delay(Timeout.InfiniteTimeSpan, token) : Task.CompletedTask;
            };
        }

        using var cts = new CancellationTokenSource();
        await using var runner = Runner(client, clock);
        await runner.EnsureStartedAsync(CancellationToken.None);
        var run = Run(runner, cts.Token);
        await entered.Task.WaitAsync(Bound);

        if (callerCancellation)
        {
            cts.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => run.WaitAsync(Bound));
        }
        else
        {
            clock.Expire();
            var error = await Assert.ThrowsExactlyAsync<TimeoutException>(() => run.WaitAsync(Bound));
            Assert.AreEqual("Copilot session timed out after 30 seconds.", error.Message);
        }

        Assert.IsTrue(run.IsCompleted);
        Assert.AreEqual(boundary == "create" ? 0 : 1, session.DisposeCount);
        Assert.AreEqual(boundary == "create" ? 0 : 1, session.UnsubscribeCount);
        Assert.IsFalse(session.WasSubscribedAtDisposal);

        client.CreateOperation = null;
        client.Session = new TransportSession();
        Assert.AreEqual("", await Run(runner));
    }

    [TestMethod]
    public async Task Run_CallerCancellationAfterIdleDoesNotReturnSuccessfulResult()
    {
        using var cts = new CancellationTokenSource();
        var client = new TransportClient
        {
            Session = new TransportSession
            {
                SendOperation = (session, _) =>
                {
                    session.Emit(Message("completed before cancellation"));
                    session.Emit(Idle());
                    cts.Cancel();
                    return Task.CompletedTask;
                }
            }
        };
        await using var runner = Runner(client);
        await runner.EnsureStartedAsync(CancellationToken.None);
        await Assert.ThrowsAsync<OperationCanceledException>(() => Run(runner, cts.Token));
        Assert.AreEqual(1, client.Session.DisposeCount);
        Assert.AreEqual(1, client.Session.UnsubscribeCount);
    }

    [TestMethod]
    public async Task Dispose_WaitsForInFlightSessionBeforeStoppingClient()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new TransportClient
        {
            Session = new TransportSession
            {
                SendOperation = async (session, token) =>
                {
                    entered.TrySetResult();
                    await release.Task.WaitAsync(token);
                    session.Emit(Idle());
                }
            }
        };
        await using var runner = Runner(client);
        await runner.EnsureStartedAsync(CancellationToken.None);
        var run = Run(runner);
        Task disposing;
        try
        {
            await entered.Task.WaitAsync(Bound);
            disposing = runner.DisposeAsync().AsTask();
            Assert.IsFalse(disposing.IsCompleted);
            Assert.AreEqual(0, client.StopCount);
        }
        finally
        {
            release.TrySetResult();
        }
        Assert.AreEqual("", await run.WaitAsync(Bound));
        await disposing.WaitAsync(Bound);
        Assert.AreEqual(1, client.Session.DisposeCount);
        Assert.AreEqual(1, client.StopCount);
        Assert.AreEqual(1, client.DisposeCount);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Dispose_ClientStopOrDisposalFailureStillRemovesWorkspace(bool disposalFails)
    {
        var failure = new IOException("synthetic shutdown failure");
        var client = new TransportClient
        {
            StopFailure = failure,
            DisposeFailure = disposalFails ? failure : null
        };
        string? directory = null;
        await using var runner = new CopilotSessionRunner(options =>
        {
            directory = options.Cwd;
            return client;
        }, TimeProvider.System);

        await runner.EnsureStartedAsync(CancellationToken.None);
        Assert.IsNotNull(directory);
        Assert.IsTrue(Directory.Exists(directory));
        if (disposalFails)
        {
            var error = await Assert.ThrowsExactlyAsync<IOException>(() => runner.DisposeAsync().AsTask());
            Assert.AreSame(failure, error);
        }
        else
        {
            await runner.DisposeAsync();
        }
        Assert.IsFalse(Directory.Exists(directory));
        await runner.DisposeAsync();
        Assert.AreEqual(1, client.StopCount);
        Assert.AreEqual(1, client.DisposeCount);
    }
}
