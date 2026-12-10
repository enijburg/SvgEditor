using Microsoft.Extensions.Logging;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Storage;

namespace SvgEditor.Web.Features.Canvas.CanvasPage;

/// <summary>Debounced persistence of committed snapshots, with serialized writes.</summary>
public sealed partial class AutoSaveService : IDisposable
{
    private readonly EditorState _editorState;
    private readonly IStorageService _storage;
    private readonly ILogger<AutoSaveService> _logger;
    private readonly TimeSpan _delay;
    private readonly SemaphoreSlim _writer = new(1, 1);
    private CancellationTokenSource? _scheduled;
    private Task _pending = Task.CompletedTask;
    private bool _disposed;

    public AutoSaveService(EditorState editorState, IStorageService storageService,
        ILogger<AutoSaveService> logger, TimeSpan? debounceDelay = null)
    {
        _editorState = editorState;
        _storage = storageService;
        _logger = logger;
        _delay = debounceDelay ?? TimeSpan.FromMilliseconds(1500);
        _editorState.OnDocumentChanged += OnDocumentChanged;
    }

    private void OnDocumentChanged()
    {
        if (_disposed || _editorState.Document is not { } document)
            return;

        _scheduled?.Cancel();
        _scheduled?.Dispose();
        _scheduled = new CancellationTokenSource();
        _pending = SaveAfterDelayAsync(document.DeepClone(), _scheduled.Token);
    }

    private async Task SaveAfterDelayAsync(SvgDocument snapshot, CancellationToken token)
    {
        try
        {
            await Task.Delay(_delay, token);
            await _writer.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                await _storage.SetAsync(StorageKeys.ActiveDocument, snapshot);
                LogSaved(_logger);
            }
            finally
            {
                _writer.Release();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer revision or disposal superseded this pending save.
        }
        catch (Exception exception)
        {
            LogSaveFailed(_logger, exception);
        }
    }

    /// <summary>Await the latest scheduled save; useful for deterministic lifecycle tests.</summary>
    public Task WhenIdleAsync() => _pending;

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _editorState.OnDocumentChanged -= OnDocumentChanged;
        _scheduled?.Cancel();
        _scheduled?.Dispose();
        // An already-started storage write may still finish. Do not dispose
        // the semaphore while that asynchronous write owns it.
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "Document auto-saved to storage.")]
    private static partial void LogSaved(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to auto-save document.")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception);
}
