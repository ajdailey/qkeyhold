using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>The text of a secret field: its memory, its characters and its limits.</summary>
public sealed class SecretEditorTests : IDisposable
{
    private const string _family = "\U0001F468\u200D\U0001F469\u200D\U0001F467";

    private readonly SecretBuffers _buffers = new();
    private readonly SecretEditor _editor = new();

    public void Dispose() => _buffers.Dispose();

    [Fact]
    public void Growth_clears_the_smaller_buffer_first()
    {
        for (var letter = 0; letter < 300; letter++)
        {
            Assert.Null(_editor.Insert("k"));
        }

        Assert.Equal(300, _editor.Text.Length);
        Assert.Equal(4, _buffers.Count);
        Assert.Equal(1, _buffers.Holding("k"));
        _editor.Clear();
        _buffers.CheckCleared();
    }

    [Fact]
    public void Deleting_leaves_nothing_behind_the_text()
    {
        _editor.Insert("mock-password");
        _editor.Move(4, select: false);
        _editor.Move(13, select: true);

        Assert.True(_editor.Delete(0));

        Assert.Equal("mock", _editor.Text);
        Assert.Equal(0, _buffers.Holding("d"));
        Assert.Equal(0, _buffers.Holding("p"));
    }

    [Fact]
    public void A_shorter_text_in_place_of_a_longer_one_leaves_nothing()
    {
        _editor.Insert("mock-password");
        _editor.SelectAll();

        _editor.Insert("xyz");

        Assert.Equal("xyz", _editor.Text);
        Assert.Equal(0, _buffers.Holding("k-p"));
        Assert.Equal(0, _buffers.Holding("word"));
    }

    [Fact]
    public void The_copy_is_the_caller_s()
    {
        _editor.Insert("mock-password");
        using var copy = _editor.Copy();

        _editor.Clear();

        Assert.Equal("mock-password", copy.Span);
        _buffers.CheckCleared();
    }

    [Theory]
    [InlineData("a", 1)]
    [InlineData("\u00E9", 1)]
    [InlineData("e\u0301", 1)]
    [InlineData("\U0001F511", 1)]
    [InlineData(_family, 1)]
    [InlineData("\U0001F1E9\U0001F1EA\U0001F1EB\U0001F1F7", 2)]
    // .NET counts a joined pair of Indic consonants as two characters.
    [InlineData("\u0915\u094D\u0937\u093F", 2)]
    [InlineData("\u1112\u1161\u11AB", 1)]
    [InlineData("\u0628\u0651\u064E", 1)]
    [InlineData("\t", 1)]
    [InlineData("\0", 1)]
    public void The_caret_and_backspace_take_whole_characters(string text, int characters)
    {
        Assert.True(_editor.Load($"<{text}>"));

        _editor.Move(_editor.Left(word: false), select: false);
        for (var each = 0; each < characters; each++)
        {
            _editor.Move(_editor.Left(word: false), select: false);
        }
        Assert.Equal(1, _editor.Caret);
        for (var each = 0; each < characters; each++)
        {
            _editor.Move(_editor.Right(word: false), select: false);
        }
        Assert.Equal(1 + text.Length, _editor.Caret);
        for (var each = 0; each < characters; each++)
        {
            Assert.True(_editor.Delete(_editor.Left(word: false)));
        }
        Assert.Equal("<>", _editor.Text);
    }

    /// <summary>Not test data: the runner cannot pass half a character on.</summary>
    [Fact]
    public void Half_a_character_is_kept_and_counts_as_one()
    {
        The_caret_and_backspace_take_whole_characters("\uD83D", 1);
        _editor.Clear();
        The_caret_and_backspace_take_whole_characters("\uDD11", 1);
    }

    /// <summary>Not test data: the runner cannot pass half a character on.</summary>
    [Fact]
    public void A_half_that_waits_goes_with_each_other_change()
    {
        Check(() => _editor.Type("a"), "1<a>2", 3);
        Check(() => _editor.Type("\uD83E"), "1<\uD83E>2", 3);
        Check(() => _editor.Insert("\uD83D\uDD11"), "1<\uD83D\uDD11>2", 4);
        Check(() => _editor.Delete(_editor.Left(word: false)), "1<>2", 2);
        Check(() => _editor.Delete(_editor.Right(word: false)), "1<2", 2);
        Check(() => MoveThen(1, () => _editor.Type("a")), "1a<>2", 2);
        Check(() => MoveThen(4, () => _editor.Type("a")), "1<>a2", 4);
        Check(() => MoveThen(4, () => _editor.Delete(5)), "1<>", 3);
        Check(() => MoveThen(5, () => _editor.Delete(1)), "1", 1);
        Check(() => MoveThen(1, () => _editor.Delete(0)), "<>2", 0);
        Check(() => MoveThen(1, () => _editor.Type("\uDD11")), "1<>2", 1);

        void Check(Action change, string text, int caret)
        {
            Assert.True(_editor.Load("1<>2"));
            _editor.Move(2, select: false);
            Assert.Null(_editor.Type("\uD83D"));
            Assert.Equal("1<\uD83D>2", _editor.Text);

            change();

            Assert.Equal(text, _editor.Text);
            Assert.Equal((caret, caret), (_editor.Caret, _editor.Anchor));
        }

        void MoveThen(int place, Action change)
        {
            _editor.Move(place, select: false);
            change();
        }
    }

    /// <summary>The half took the place of a line end, so a mark behind it joins the letter.</summary>
    [Fact]
    public void The_caret_leaves_a_character_that_joins_when_a_half_goes()
    {
        TypeHalf();
        Assert.Null(_editor.Type("a"));
        Assert.Equal("e\u0301a", _editor.Text);

        TypeHalf();
        _editor.Move(1, select: false);
        Assert.Null(_editor.Type("a"));
        Assert.Equal("e\u0301a", _editor.Text);

        TypeHalf();
        Assert.Null(_editor.Type("\uDD11"));
        Assert.Equal("e\uD83D\uDD11\u0301", _editor.Text);

        void TypeHalf()
        {
            Assert.True(_editor.Load("e\n\u0301"));
            _editor.Move(1, select: false);
            _editor.Move(2, select: true);
            Assert.Null(_editor.Type("\uD83D"));
        }
    }

    [Fact]
    public void A_half_that_waits_takes_no_room()
    {
        _editor.LargestLength = 5;
        _editor.Insert("mock");
        Assert.Null(_editor.Type("\uD83D"));
        Assert.Null(_editor.Insert("s"));
        Assert.Equal("mocks", _editor.Text);
    }

    [Theory]
    [InlineData("e\u0301")]
    [InlineData("\u00E9")]
    [InlineData("\uFB01\u212B")]
    public void Text_is_passed_on_as_it_was_typed(string text)
    {
        foreach (var unit in text)
        {
            _editor.Insert([unit]);
        }

        using var copy = _editor.Copy();
        Assert.True(copy.Span.SequenceEqual(text));
    }

    [Fact]
    public void A_mark_typed_later_joins_and_the_caret_follows()
    {
        _editor.Insert("ex");
        _editor.Move(1, select: false);

        _editor.Insert("\u0301");

        Assert.Equal(2, _editor.Caret);
        Assert.Equal(0, _editor.Left(word: false));
    }

    [Fact]
    public void Neighbors_that_join_after_a_deletion_keep_the_caret_outside()
    {
        _editor.Insert("\U0001F1E9x\U0001F1EA");
        _editor.Move(3, select: false);

        _editor.Delete(_editor.Left(word: false));

        Assert.Equal("\U0001F1E9\U0001F1EA", _editor.Text);
        Assert.Equal(4, _editor.Caret);
    }

    [Fact]
    public void A_text_over_the_largest_length_is_refused_as_a_whole()
    {
        _editor.LargestLength = 8;
        Assert.Null(_editor.Insert("12345"));

        Assert.Equal(SecretRefusal.TooLong, _editor.Insert("6789"));
        Assert.Equal("12345", _editor.Text);
        Assert.Null(_editor.Insert("678"));
        _editor.SelectAll();
        Assert.Null(_editor.Insert("abcdefgh"));
        Assert.Equal("abcdefgh", _editor.Text);
    }

    [Fact]
    public void A_character_in_two_halves_is_taken_or_refused_whole()
    {
        _editor.LargestLength = 3;
        _editor.Type("\uD83D");
        Assert.Null(_editor.Type("\uDD11"));
        Assert.Equal("\U0001F511", _editor.Text);
        Assert.Equal(2, _editor.Caret);

        Assert.Null(_editor.Type("\uD83D"));
        Assert.Equal(SecretRefusal.TooLong, _editor.Type("\uDD11"));
        Assert.Equal("\U0001F511", _editor.Text);

        Assert.Equal(SecretRefusal.ControlCharacter, _editor.Type("\uDD11"));
        Assert.Null(_editor.Type("\uD83D"));
        Assert.Null(_editor.Type("x"));
        Assert.Equal("\U0001F511x", _editor.Text);
    }

    /// <summary>Not test data: the runner cannot pass half a character on.</summary>
    [Fact]
    public void An_edit_beside_a_stored_control_character_leaves_it()
    {
        foreach (var odd in new[] { "\0", "\t", "\r\n", "\u2028", "\u200B", "\uD83D", "\uDD11" })
        {
            Assert.True(_editor.Load($"a{odd}b"));
            _editor.Move(1, select: false);
            _editor.Type("1");
            _editor.Move(2 + odd.Length, select: false);
            _editor.Type("2");
            Assert.True(_editor.Delete(_editor.Left(word: false)));
            Assert.True(_editor.Delete(_editor.Right(word: false)));

            Assert.Equal($"a1{odd}", _editor.Text);
        }
    }

    /// <summary>Not test data: the runner cannot pass half a character on.</summary>
    [Fact]
    public void A_paste_with_a_control_character_or_half_a_character_is_refused_whole()
    {
        _editor.Insert("old");
        string[] broken = ["a\0b", "a\tb", "\u001B[0m", "a\u007F", "a\u0080", "\uD83D", "a\uDD11b"];
        foreach (var text in broken)
        {
            Assert.Equal(SecretRefusal.ControlCharacter, _editor.Insert(text));
            Assert.Equal("old", _editor.Text);
        }
    }

    [Fact]
    public void A_stored_text_is_loaded_as_it_is_or_not_at_all()
    {
        var longest = new string('m', SecretEditor.LargestLoaded);
        string[] stored =
        [
            "mock\n",
            "mock\r\n\r\n",
            "mo\nck",
            "mo\0c\tk",
            "\uD83D",
            "\u2028",
            "",
            longest,
        ];
        foreach (var text in stored)
        {
            Assert.True(_editor.Load("before"));
            Assert.True(_editor.Load(text));
            using var copy = _editor.Copy();
            Assert.True(copy.Span.SequenceEqual(text));
            Assert.Equal(text.Length, _editor.Caret);
        }

        Assert.False(_editor.Load(longest + "m"));

        Assert.Equal(longest, _editor.Text);
        Assert.Equal(SecretRefusal.TooLong, _editor.Insert("m"));
        Assert.True(_editor.Load("x"));
        Assert.Equal(0, _buffers.Holding("m"));
    }

    [Theory]
    [InlineData("mock\n", "mock", null)]
    [InlineData("mock\r\n", "mock", null)]
    [InlineData("mock\r\n\r\n", "mock", null)]
    [InlineData("mock\u2028", "mock", null)]
    [InlineData(" mock  ", " mock  ", null)]
    [InlineData("\n", "", null)]
    [InlineData("", "", null)]
    [InlineData("mock\nword", "", SecretRefusal.SeveralLines)]
    [InlineData("\nmock", "", SecretRefusal.SeveralLines)]
    [InlineData("mock\u0085word", "", SecretRefusal.SeveralLines)]
    public void Line_ends_go_at_the_end_and_are_refused_elsewhere(
        string pasted,
        string text,
        object? refusal
    )
    {
        Assert.Equal((SecretRefusal?)refusal, _editor.Insert(pasted));

        Assert.Equal(text, _editor.Text);
    }

    [Fact]
    public void Words_are_found_only_when_the_text_shows()
    {
        const string text = "one  two.three";
        _editor.Insert(text);
        _editor.Move(7, select: false);

        Assert.Equal(0, _editor.Left(word: true));
        Assert.Equal(text.Length, _editor.Right(word: true));
        _editor.SelectWord(1);
        Assert.Equal((0, text.Length), (_editor.Start, _editor.End));

        _editor.IsOneWord = false;
        Assert.Equal([9, 8, 5, 0], Walk(text.Length, word => _editor.Left(word)));
        Assert.Equal([5, 8, 9, 14], Walk(0, word => _editor.Right(word)));
        _editor.SelectWord(6);
        Assert.Equal((5, 8), (_editor.Start, _editor.End));
        _editor.SelectWord(text.Length);
        Assert.Equal((9, 14), (_editor.Start, _editor.End));

        int[] Walk(int from, Func<bool, int> next)
        {
            _editor.Move(from, select: false);
            var places = new int[4];
            for (var step = 0; step < places.Length; step++)
            {
                places[step] = next(true);
                _editor.Move(places[step], select: false);
            }
            return places;
        }
    }
}
