using System.Text;
using System.Xml;
using QKeyhold.Kdbx.Xml;

namespace QKeyhold.Kdbx.Tests;

public sealed class ParserInputTests
{
    /// <summary>A name longer than the array makes the parser take a larger one.</summary>
    [Fact]
    public void Every_array_of_the_parser_is_cleared()
    {
        var text = $"<a><{new string('x', 20_000)}/>mock</a>";
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var input = new ParserInput(source);
        using (var reader = XmlReader.Create(input))
        {
            while (reader.Read()) { }
        }
        var arrays = input.Given;

        input.Dispose();
        input.Dispose();

        Assert.True(arrays.Count > 1);
        Assert.All(arrays, array => Assert.False(array.AsSpan().ContainsAnyExcept('\0')));
    }

    /// <summary>
    /// <see cref="ParserInput"/> sees a larger array when it already has text, which a collection can have
    /// copied. That is the start of the long name, never a value in front of it.
    /// </summary>
    [Fact]
    public void A_larger_array_of_the_parser_has_only_the_long_name()
    {
        for (var before = 0; before < 4200; before += 61)
        {
            var name = new string('x', 5000);
            using var text = new Watched(
                $"<a>{new string('p', before)}<b>mock</b><{name}/><b>mock</b></a>"
            );
            using (var reader = XmlReader.Create(text))
            {
                while (reader.Read()) { }
            }

            Assert.Equal("", text.FirstSeen[0]);
            Assert.True(text.FirstSeen.Count > 1);
            Assert.All(text.FirstSeen.Skip(1), each =>
                Assert.False(each.AsSpan().ContainsAnyExcept('x'))
            );
        }
    }

    /// <summary>Notes what each array has when the parser first hands it over.</summary>
    private sealed class Watched(string text) : TextReader
    {
        private readonly List<char[]> _arrays = [];
        private int _position;

        internal List<string> FirstSeen { get; } = [];

        public override int Read(char[] buffer, int index, int count)
        {
            if (!_arrays.Contains(buffer))
            {
                _arrays.Add(buffer);
                FirstSeen.Add(new string(buffer).TrimEnd('\0'));
            }
            count = Math.Min(count, text.Length - _position);
            text.CopyTo(_position, buffer, index, count);
            _position += count;
            return count;
        }
    }
}
