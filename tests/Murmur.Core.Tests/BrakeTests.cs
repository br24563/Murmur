using Murmur.Core;
using Xunit;

namespace Murmur.Core.Tests;

public class BrakeTests
{
    private long time = 1000;
    private Brake New() => new(() => time);
    private static TaskCompletionSource<bool> Question() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public void A_touch_cancels_at_once_and_does_not_wait_for_what_listens()
    {
        var brake = New(); var work = new CancellationTokenSource(); using var let = new ManualResetEventSlim();
        work.Token.Register(() => let.Wait(5000));   // such as a program that is slow to end
        brake.On(work, 0);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(brake.Touch(false));
        Assert.True(work.IsCancellationRequested);
        Assert.True(clock.ElapsedMilliseconds < 1000);
        let.Set();
    }

    [Fact]
    public void The_grace_time_counts()
    {
        var brake = New(); var work = new CancellationTokenSource();
        brake.On(work, 1700);
        time = 1700; Assert.False(brake.Touch(false)); Assert.False(work.IsCancellationRequested);
        time = 1701; Assert.True(brake.Touch(false)); Assert.True(work.IsCancellationRequested);
    }

    [Fact]
    public void While_a_question_is_open_only_escape_counts_and_means_no()
    {
        var brake = New(); var work = new CancellationTokenSource(); var question = Question();
        brake.On(work, 0); brake.Asks(question);
        Assert.False(brake.Touch(false)); Assert.False(question.Task.IsCompleted); Assert.False(work.IsCancellationRequested);
        Assert.True(brake.Touch(true));
        Assert.False(question.Task.Result);
        // A Yes that comes after it is too late.
        Assert.False(question.TrySetResult(true)); Assert.False(question.Task.Result);
        Assert.False(work.IsCancellationRequested);
    }

    [Fact]
    public void After_the_answer_the_grace_time_starts_again()
    {
        var brake = New(); var work = new CancellationTokenSource();
        brake.On(work, 0); brake.Asks(Question()); brake.Answered(1800);
        Assert.False(brake.Touch(false));
        time = 1801; Assert.True(brake.Touch(false)); Assert.True(work.IsCancellationRequested);
    }

    [Fact]
    public void Only_what_runs_now_is_stopped()
    {
        var brake = New(); var (old, next) = (new CancellationTokenSource(), new CancellationTokenSource());
        Assert.False(brake.Touch(false));
        brake.On(old, 0); brake.On(next, 0);
        Assert.True(brake.Touch(false)); Assert.True(next.IsCancellationRequested); Assert.False(old.IsCancellationRequested);
        Assert.False(brake.Touch(false));   // already stopping
        brake.Off(); Assert.False(brake.Touch(true));
    }
}
