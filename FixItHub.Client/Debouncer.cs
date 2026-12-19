namespace FixItHub.Client;

/// <summary>
/// Delays an action until the user stops typing and cancels the previous run, so an older (slower) response can never
/// replace the result of a newer search. The action receives a token that is cancelled when a newer call arrives.
/// </summary>
public sealed class Debouncer : IDisposable
{
    private CancellationTokenSource? current;

    public async Task RunAsync(Func<CancellationToken, Task> action, int delayMilliseconds = 300)
    {
        current?.Cancel();
        current?.Dispose();
        var source = current = new CancellationTokenSource();
        // Read the token once, up front: a newer call disposes this source, and CancellationTokenSource.Token throws after disposal.
        var token = source.Token;
        try
        {
            if (delayMilliseconds > 0) await Task.Delay(delayMilliseconds, token);
            await action(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { /* superseded by a newer search */ }
    }

    public void Dispose() { current?.Cancel(); current?.Dispose(); }
}
