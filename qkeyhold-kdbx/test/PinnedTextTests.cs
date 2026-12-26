using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using QKeyhold.Kdbx.Xml;

namespace QKeyhold.Kdbx.Tests;

public sealed class PinnedTextTests
{
    [Fact]
    public void The_text_is_cleared_before_it_is_let_go_and_once()
    {
        using var owner = new Owner("mock text");
        var text = new PinnedText(owner.Memory);
        Assert.Equal((1, 0), (owner.Pinned, owner.Released));
        Assert.True(owner.HasText);

        text.Dispose();
        Assert.Equal((1, 1), (owner.Pinned, owner.Released));
        Assert.False(owner.HadTextWhenReleased);

        // Whoever gets the memory next may have written here.
        owner.Memory.Span[0] = 'x';
        text.Dispose();
        Assert.Equal((1, 1), (owner.Pinned, owner.Released));
        Assert.True(owner.HasText);
    }

    /// <summary>In a process of its own, because the collector decides by what else is in memory.</summary>
    [Theory]
    [InlineData(nameof(Stays_in_place))]
    [InlineData(nameof(Forgotten_text_is_cleared))]
    public async Task With_collections(string way)
    {
        var (code, text) = await ChildTest.RunAsync(typeof(PinnedTextTests), way);
        Assert.True(code == 0, text);
        Assert.DoesNotContain("Total: 0", text, StringComparison.Ordinal);
    }

    [Fact(Explicit = true)]
    public void Stays_in_place()
    {
        var moved = 0;
        for (var i = 0; i < 50; i++)
        {
            // What lies in front of the arrays and is let go of makes room to move them to.
            _ = new byte[80_000];
            var other = new char[4097];
            using var source = new MemoryStream(Encoding.UTF8.GetBytes("<a>mock</a>"));
            using var input = new ParserInput(source);
            using var reader = XmlReader.Create(input);
            var array = Assert.Single(input.Given);
            Assert.Contains("mock", new string(array), StringComparison.Ordinal);
            var (here, there) = (Address(array), Address(other));

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, true);

            Assert.Equal(here, Address(array));
            moved += Address(other) == there ? 0 : 1;
        }
        Assert.True(moved > 0);
    }

    [Fact(Explicit = true)]
    public void Forgotten_text_is_cleared()
    {
        var array = "mock text".ToCharArray();
        Forget(array);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.All(array, each => Assert.Equal('\0', each));
    }

    [System.Runtime.CompilerServices.MethodImpl(
        System.Runtime.CompilerServices.MethodImplOptions.NoInlining
    )]
#pragma warning disable CA2000 // This is the defect that the finalizer is for.
    private static void Forget(char[] array) => _ = new PinnedText(array);
#pragma warning restore CA2000

    private static nint Address(char[] array) => Marshal.UnsafeAddrOfPinnedArrayElement(array, 0);

    /// <summary>Counts the calls and looks at the text when it is let go.</summary>
    private sealed class Owner(string text) : MemoryManager<char>
    {
        private readonly char[] _text = text.ToCharArray();

        internal int Pinned { get; private set; }

        internal int Released { get; private set; }

        internal bool HadTextWhenReleased { get; private set; }

        internal bool HasText => _text.AsSpan().ContainsAnyExcept('\0');

        public override Span<char> GetSpan() => _text;

        public override unsafe MemoryHandle Pin(int elementIndex = 0)
        {
            Pinned++;
            return new MemoryHandle(null, default, this);
        }

        public override void Unpin()
        {
            Released++;
            HadTextWhenReleased = HasText;
        }

        protected override void Dispose(bool disposing) { }
    }
}
