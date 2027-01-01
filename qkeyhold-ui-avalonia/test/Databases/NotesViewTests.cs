using QKeyhold.Ui.Databases;

namespace QKeyhold.Ui.Tests.Databases;

public sealed class NotesViewTests
{
    [Theory]
    [InlineData("", 1)]
    [InlineData("short\nnotes", 1)]
    public void Short_notes_are_one_part(string text, int parts) =>
        Assert.Equal(parts, NotesView.Split(text).Count());

    [Fact]
    public void Parts_of_long_notes_make_the_whole_text()
    {
        var words = string.Concat(Enumerable.Range(0, 3000).Select(i => $"w{i} "));
        Assert.Equal(words, string.Join(' ', NotesView.Split(words)));
        var lines = words.Replace(' ', '\n');
        Assert.Equal(lines, string.Join('\n', NotesView.Split(lines)));
        // Without a place to split, no character is cut in two.
        var faces = "x" + string.Concat(Enumerable.Repeat("\U0001F600", 3000));
        Assert.Equal(faces, string.Concat(NotesView.Split(faces)));
        Assert.All(NotesView.Split(faces), part => Assert.False(char.IsLowSurrogate(part[0])));
    }
}
