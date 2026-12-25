using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests;

/// <summary>
/// Linux with a drive that has neither links nor a rename that refuses a taken name, as FAT on macOS and
/// many mounted clouds.
/// </summary>
/// <param name="claimed">Runs once the empty file has the name.</param>
/// <param name="hasLinks">Whether the drive has links after all.</param>
/// <param name="numbersChange">Whether a file has another number at each question.</param>
internal sealed class BareDrive(
    Action? claimed = null,
    bool hasLinks = false,
    bool numbersChange = false
) : UnixTraits
{
    public override string UserSettings(Func<string, string?> environment, string home) => home;

    private protected override UnixFile Files { get; } =
        new BareFile(claimed, hasLinks, numbersChange);

    private sealed class BareFile(Action? claimed, bool hasLinks, bool numbersChange) : LinuxFile
    {
        private Action? _claimed = claimed;
        private bool _isClaiming;
        private long _numbers;

        private protected override bool? Rename(byte[] source, byte[] target) => null;

        private protected override bool? Link(byte[] source, byte[] target)
        {
            _isClaiming = true;
            return hasLinks ? base.Link(source, target) : null;
        }

        private protected override UnixStatus? StatusOf(int number)
        {
            var status = base.StatusOf(number);
            if (_isClaiming)
            {
                Interlocked.Exchange(ref _claimed, null)?.Invoke();
            }
            return numbersChange && status is { } known
                ? known with
                {
                    Node = Interlocked.Increment(ref _numbers),
                }
                : status;
        }
    }
}
