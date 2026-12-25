namespace Murmur.Core;

/// <summary>
/// The owner's stop, without the UI thread. The hook thread calls <see cref="Touch"/> on a key, a click or a firm mouse move, and the
/// running work's token is cancelled there and then: a busy or sleeping UI thread cannot let one more prepared step out. The UI thread
/// says what runs, and only shows the rest. Every member may be called on any thread.
/// </summary>
public sealed class Brake(Func<long>? clock = null)
{
    private readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    private readonly object gate = new();
    private CancellationTokenSource? work;
    private TaskCompletionSource<bool>? question;
    private long grace;

    /// <summary>This runs now. It can be stopped from <paramref name="after"/> on, because the end of the owner's own key press is no stop.</summary>
    public void On(CancellationTokenSource running, long after) { lock (gate) { work = running; question = null; grace = after; } }

    /// <summary>A question is open: only Escape counts, as No.</summary>
    public void Asks(TaskCompletionSource<bool> open) { lock (gate) question = open; }

    /// <summary>The question was answered.</summary>
    public void Answered(long after) { lock (gate) { question = null; grace = after; } }

    /// <summary>Nothing runs any more.</summary>
    public void Off() { lock (gate) { work = null; question = null; } }

    /// <summary>The owner touched something. True when that stopped the work or refused the question.</summary>
    public bool Touch(bool escape)
    {
        lock (gate)
        {
            // Escape is always No. A Yes that was given first stays, and one that comes later is too late.
            if (question is not null) return escape && question.TrySetResult(false);
            if (work is null || work.IsCancellationRequested || now() <= grace) return false;
            // The token counts as cancelled at once. What listens to it, such as ending the AI's program, runs elsewhere: Windows
            // takes a hook away that answers slowly.
            _ = work.CancelAsync();
            return true;
        }
    }
}
