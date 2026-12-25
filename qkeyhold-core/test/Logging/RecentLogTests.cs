using QKeyhold.Core.Logging;

namespace QKeyhold.Core.Tests.Logging;

public sealed class RecentLogTests
{
    [Fact]
    public void The_oldest_line_goes_past_the_capacity()
    {
        var recent = new RecentLog();
        for (var i = 0; i <= RecentLog.Capacity; i++)
        {
            recent.Add($"{i}", warning: false);
        }

        Assert.Equal(RecentLog.Capacity, recent.Snapshot().Count);
        Assert.Equal("1", recent.Snapshot()[0]);
    }

    [Fact]
    public void A_long_line_is_cut()
    {
        var recent = new RecentLog();
        recent.Add(new string('x', RecentLog.MaxLength + 1), warning: false);

        Assert.Equal(RecentLog.MaxLength, recent.Snapshot()[0].Length);
    }

    [Fact]
    public void A_cut_leaves_no_half_of_a_character()
    {
        var recent = new RecentLog();
        var text = new string('x', RecentLog.MaxLength - 1);
        recent.Add(text + "\U0001f600", warning: false);

        Assert.Equal(text, recent.Snapshot()[0]);
    }

    [Fact]
    public void Only_a_warning_raises_the_event()
    {
        var recent = new RecentLog();
        var raised = 0;
        recent.Warned += () => raised++;

        recent.Add("fine", warning: false);
        recent.Add("bad", warning: true);

        Assert.Equal(1, raised);
    }
}
