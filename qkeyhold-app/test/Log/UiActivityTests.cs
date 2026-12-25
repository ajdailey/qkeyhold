using QKeyhold.App.Log;

namespace QKeyhold.App.Tests.Log;

public sealed class UiActivityTests
{
    private readonly UiActivity _activity = new();

    [Fact]
    public void Without_an_operation_the_time_is_the_toolkits() =>
        Assert.Equal("in the toolkit", _activity.Trail());

    [Fact]
    public void Nested_operations_show_outermost_first()
    {
        var trail = "";
        _activity.Run("Outer", () => _activity.Run("Inner", () => trail = _activity.Trail()));

        Assert.Matches(@"^in Outer > Inner \(\d+ ms\)$", trail);
    }

    [Fact]
    public void A_flood_of_frames_and_the_probe_leave_the_command_before_them()
    {
        _activity.Run("Paste", () => { });
        for (var i = 0; i < 3 * UiActivity.Recent; i++)
        {
            _activity.Run("frame", () => { });
            _activity.Run("paint", () => { });
            _activity.Run(UiActivity.Probe, () => { });
        }

        Assert.Equal("in the toolkit; before it paint, frame, Paste", _activity.Trail());
    }

    [Fact]
    public void The_last_finished_operations_show_newest_first_also_after_a_failure()
    {
        for (var i = 0; i < UiActivity.Recent; i++)
        {
            _activity.Run($"Op{i}", () => { });
        }
        Assert.Throws<InvalidOperationException>(() =>
            _activity.Run("Failed", () => throw new InvalidOperationException())
        );

        Assert.Equal(
            "in the toolkit; before it Failed, Op7, Op6, Op5, Op4, Op3, Op2, Op1",
            _activity.Trail()
        );
    }
}
