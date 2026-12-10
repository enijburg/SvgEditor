using Microsoft.Extensions.Logging.Abstractions;
using SvgEditor.Web.Features.Canvas.CanvasPage;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Shared.Storage;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Features.Canvas.CanvasPage;

[TestClass]
public sealed class AutoSaveServiceTests
{
    private static EditorState CreateState() => new()
    {
        Document = new SvgDocument { Elements = [new SvgRect { Id = "a", X = 10 }] }
    };

    [TestMethod]
    public async Task SelectionOnly_DoesNotScheduleSave()
    {
        var state = CreateState();
        var storage = new InMemoryStorageService();
        using var saver = new AutoSaveService(state, storage, NullLogger<AutoSaveService>.Instance, TimeSpan.Zero);

        state.SelectedElementIds = ["a"];
        state.NotifyStateChanged();
        await saver.WhenIdleAsync();

        Assert.IsFalse(storage.ContainsKey(StorageKeys.ActiveDocument));
    }

    [TestMethod]
    public async Task CommittedDocument_IsSavedAsDetachedSnapshot()
    {
        var state = CreateState();
        var storage = new InMemoryStorageService();
        using var saver = new AutoSaveService(state, storage, NullLogger<AutoSaveService>.Instance, TimeSpan.Zero);
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", 5, 0));
        await saver.WhenIdleAsync();

        var saved = await storage.GetAsync<SvgDocument>(StorageKeys.ActiveDocument);
        Assert.IsNotNull(saved);
        Assert.AreEqual(15, ((SvgRect)saved.FindById("a")!).X);
    }

    [TestMethod]
    public async Task FailedTransaction_DoesNotPersistDraft()
    {
        var state = CreateState();
        var storage = new InMemoryStorageService();
        using var saver = new AutoSaveService(state, storage, NullLogger<AutoSaveService>.Instance, TimeSpan.Zero);

        Assert.ThrowsExactly<InvalidOperationException>(() => state.Commit("failure", _ =>
            throw new InvalidOperationException("Synthetic failure")));
        await saver.WhenIdleAsync();

        Assert.IsFalse(storage.ContainsKey(StorageKeys.ActiveDocument));
    }

    [TestMethod]
    public async Task NewerSave_WaitsForInFlightWriteAndWins()
    {
        var state = CreateState();
        var storage = new DelayedStorage();
        using var saver = new AutoSaveService(state, storage, NullLogger<AutoSaveService>.Instance, TimeSpan.Zero);
        var move = new UpdateElementHandler(state);

        await move.Handle(new UpdateElementCommand("a", 5, 0));
        await storage.FirstWriteStarted.Task;
        await move.Handle(new UpdateElementCommand("a", 10, 0));
        Assert.AreEqual(1, storage.WriteCount);
        storage.ReleaseFirstWrite.TrySetResult();
        await saver.WhenIdleAsync();

        var saved = await storage.GetAsync<SvgDocument>(StorageKeys.ActiveDocument);
        Assert.IsNotNull(saved);
        Assert.AreEqual(25, ((SvgRect)saved.FindById("a")!).X);
        Assert.AreEqual(2, storage.WriteCount);
    }

    [TestMethod]
    public async Task FailedWrite_DoesNotPoisonWriterAndDisposalStopsFutureSaves()
    {
        var state = CreateState();
        var storage = new FailingOnceStorage();
        using var saver = new AutoSaveService(state, storage, NullLogger<AutoSaveService>.Instance, TimeSpan.Zero);
        var move = new UpdateElementHandler(state);

        await move.Handle(new UpdateElementCommand("a", 5, 0));
        await saver.WhenIdleAsync();
        Assert.AreEqual(15d, ((SvgRect)state.Document!.FindById("a")!).X);
        Assert.IsNull(await storage.GetAsync<SvgDocument>(StorageKeys.ActiveDocument));
        Assert.AreEqual(1, storage.WriteCount);

        await move.Handle(new UpdateElementCommand("a", 10, 0));
        await saver.WhenIdleAsync();
        var saved = await storage.GetAsync<SvgDocument>(StorageKeys.ActiveDocument);
        Assert.IsNotNull(saved);
        Assert.AreEqual(25d, ((SvgRect)saved.FindById("a")!).X);
        Assert.AreEqual(2, storage.WriteCount);

        saver.Dispose();
        saver.Dispose();
        await move.Handle(new UpdateElementCommand("a", 5, 0));
        await saver.WhenIdleAsync();
        Assert.AreEqual(30d, ((SvgRect)state.Document!.FindById("a")!).X);
        Assert.AreEqual(2, storage.WriteCount);
    }

    private sealed class FailingOnceStorage : IStorageService
    {
        private readonly InMemoryStorageService _inner = new();

        public int WriteCount { get; private set; }

        public Task<T?> GetAsync<T>(string key) => _inner.GetAsync<T>(key);
        public Task RemoveAsync(string key) => _inner.RemoveAsync(key);

        public Task SetAsync<T>(string key, T value)
        {
            WriteCount++;
            return WriteCount == 1
                ? Task.FromException(new InvalidOperationException("Synthetic write failure"))
                : _inner.SetAsync(key, value);
        }
    }

    private sealed class DelayedStorage : IStorageService
    {
        private readonly InMemoryStorageService _inner = new();
        public TaskCompletionSource FirstWriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int WriteCount { get; private set; }

        public Task<T?> GetAsync<T>(string key) => _inner.GetAsync<T>(key);
        public Task RemoveAsync(string key) => _inner.RemoveAsync(key);

        public async Task SetAsync<T>(string key, T value)
        {
            WriteCount++;
            if (WriteCount == 1)
            {
                FirstWriteStarted.TrySetResult();
                await ReleaseFirstWrite.Task;
            }

            await _inner.SetAsync(key, value);
        }
    }
}
