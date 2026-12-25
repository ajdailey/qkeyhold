using QKeyhold.App.Controller;
using QKeyhold.App.View;

namespace QKeyhold.App.Tests.Controller;

public sealed class BusyWorkTests : IDisposable
{
    private readonly Services _services = new();
    private readonly List<bool> _busy = [];
    private readonly BusyWork _work;

    public BusyWorkTests() =>
        _work = new BusyWork(_services.App.Workers, _services.Ui, new BusyCounter(_busy.Add));

    public void Dispose() => _services.Dispose();

    [Fact]
    public void Busy_shows_until_the_result_was_handled()
    {
        var result = 0;
        Assert.True(_work.Start("add", _ => 1 + 1, sum => result = sum));
        Assert.Equal([true], _busy);

        _services.Ui.RunNext();

        Assert.Equal(2, result);
        Assert.Equal([true, false], _busy);
    }

    [Fact]
    public void Work_that_throws_clears_busy_without_a_result()
    {
        var handled = false;
        _work.Start<int>("fail", _ => throw new InvalidOperationException(), _ => handled = true);

        // The result, and the logged failure's marker has no listener here.
        _services.Ui.RunNext();

        Assert.False(handled);
        Assert.Equal([true, false], _busy);
    }

    [Fact]
    public void A_result_handler_that_throws_clears_busy()
    {
        _work.Start("add", _ => 1, _ => throw new InvalidOperationException());

        Assert.Throws<InvalidOperationException>(_services.Ui.RunNext);
        Assert.Equal([true, false], _busy);
    }

    [Fact]
    public async Task Closed_workers_leave_nothing_busy()
    {
        await _services.App.Workers.CloseAsync(TestSettings.Bound);

        Assert.False(_work.Start("late", _ => 1, _ => { }));
        Assert.Equal([true, false], _busy);
    }

    [Fact]
    public void Busy_changes_only_with_the_first_and_last_task()
    {
        var counter = new BusyCounter(_busy.Add);
        counter.Raise();
        counter.Raise();
        counter.Lower();
        counter.Lower();

        Assert.Equal([true, false], _busy);
        Assert.Throws<InvalidOperationException>(counter.Lower);
    }
}
