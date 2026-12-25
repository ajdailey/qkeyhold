using System.Buffers;
using System.Globalization;
using System.Text.Unicode;
using QKeyhold.Core.Security;

namespace QKeyhold.Tool;

/// <summary>Reads a password from the terminal or a file descriptor.</summary>
internal sealed class ConsolePassword : IPasswordSource
{
    /// <summary>The most characters or bytes. A longer one is an error, never cut.</summary>
    internal const int Longest = 4096;

    public SecretText Ask()
    {
        if (Console.IsInputRedirected)
        {
            throw new ToolException("No terminal to ask at. Use --password-fd.");
        }
        Console.Error.Write("Password: ");
        try
        {
            return ReadKeys(() => Console.ReadKey(intercept: true));
        }
        finally
        {
            Console.Error.WriteLine();
        }
    }

    /// <summary>
    /// Opens the descriptor by its name in <c>/dev/fd</c>, which Linux and macOS have. On Windows only
    /// 0, the standard input, can be read.
    /// </summary>
    public SecretText Read(int descriptor)
    {
        using var stream =
            descriptor == 0
                ? Console.OpenStandardInput()
                : new FileStream(
                    "/dev/fd/" + descriptor.ToString(CultureInfo.InvariantCulture),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    // No buffer, which would keep the password.
                    bufferSize: 0
                );
        return ReadLine(stream);
    }

    /// <summary>Collects keys up to Enter. Backspace takes the last character back.</summary>
    internal static SecretText ReadKeys(Func<ConsoleKeyInfo> next)
    {
        using var typed = new SecretCharacters();
        while (true)
        {
            var key = next();
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    return new SecretText(typed.Span);
                case ConsoleKey.Backspace:
                    typed.RemoveLast();
                    break;
                default:
                    // Arrows and function keys have no character.
                    if (!char.IsControl(key.KeyChar))
                    {
                        typed.Add(key.KeyChar);
                    }
                    break;
            }
        }
    }

    /// <summary>Reads up to a line end or the end of the stream.</summary>
    internal static SecretText ReadLine(Stream stream)
    {
        using var bytes = new SecretBytes(Longest + 1);
        var length = 0;
        // One byte at a time, so nothing behind the line is taken.
        while (stream.Read(bytes.Span.Slice(length, 1)) > 0 && bytes.Span[length] != '\n')
        {
            length++;
            if (length > Longest)
            {
                throw new ToolException("The password is too long.");
            }
        }
        if (length > 0 && bytes.Span[length - 1] == '\r')
        {
            length--;
        }
        var characters = GC.AllocateArray<char>(Longest, pinned: true);
        try
        {
            // Not replaced by a mark: the password would be another one.
            if (
                Utf8.ToUtf16(
                    bytes.Span[..length],
                    characters,
                    out _,
                    out var count,
                    replaceInvalidSequences: false
                ) != OperationStatus.Done
            )
            {
                throw new ToolException("The password is no valid UTF-8.");
            }
            return new SecretText(characters.AsSpan(0, count));
        }
        finally
        {
            Array.Clear(characters);
        }
    }

    /// <summary>Characters typed so far, cleared on <see cref="Dispose"/>.</summary>
    private sealed class SecretCharacters : IDisposable
    {
        private readonly char[] _characters = GC.AllocateArray<char>(Longest, pinned: true);
        private int _length;

        internal ReadOnlySpan<char> Span => _characters.AsSpan(0, _length);

        internal void Add(char character)
        {
            if (_length == _characters.Length)
            {
                throw new ToolException("The password is too long.");
            }
            _characters[_length] = character;
            _length++;
        }

        internal void RemoveLast()
        {
            var count = Math.Min(_length, 1);
            if (_length > 1 && char.IsLowSurrogate(_characters[_length - 1]))
            {
                count = 2;
            }
            _length -= count;
            Array.Clear(_characters, _length, count);
        }

        public void Dispose() => Array.Clear(_characters);
    }
}
