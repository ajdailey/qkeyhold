using System.Buffers.Binary;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Format;

/// <summary>Writes the encrypted fields that stand before the document.</summary>
internal static class InnerHeaderWriter
{
    /// <summary>Writes the fields.</summary>
    /// <param name="output">The content of the file.</param>
    /// <param name="key">The key of the protected values, for ChaCha20.</param>
    /// <param name="attachments">The contents in the order of their numbers.</param>
    /// <param name="unknown">Fields this program does not know.</param>
    internal static void Write(
        ContentOutput output,
        ReadOnlySpan<byte> key,
        IEnumerable<SecretValue> attachments,
        IEnumerable<UnknownInnerField> unknown
    )
    {
        Start(output, InnerField.Cipher, sizeof(int));
        output.Write([(byte)InnerCipherKind.ChaCha20, 0, 0, 0]);
        Start(output, InnerField.Key, key.Length);
        output.Write(key);
        SecretRead<int> write = bytes =>
        {
            output.Write(bytes);
            return 0;
        };
        var count = 0;
        foreach (var attachment in attachments)
        {
            output.Budget.CheckObjects(++count);
            output.Budget.Retain(ModelSize.AttachmentPlace);
            output.Pool.Take(attachment.Length);
            Start(output, InnerField.Attachment, checked(attachment.Length + 1));
            output.Write([attachment.IsProtected ? InnerField.ProtectedFlag : (byte)0]);
            attachment.Read(write);
        }
        count = 0;
        foreach (var field in unknown)
        {
            output.Budget.CheckObjects(++count);
            output.Budget.Retain(ModelSize.UnknownPart);
            output.Pool.Take(field.Value.Length);
            Start(output, field.Id, field.Value.Length);
            field.Value.Read(write);
        }
        Start(output, InnerField.End, 0);
    }

    private static void Start(ContentOutput output, byte id, int size)
    {
        Span<byte> start = stackalloc byte[1 + sizeof(int)];
        start[0] = id;
        BinaryPrimitives.WriteInt32LittleEndian(start[1..], size);
        output.Write(start);
    }
}

/// <summary>The fields of the inner header, by their number in the file.</summary>
internal static class InnerField
{
    internal const byte End = 0;
    internal const byte Cipher = 1;
    internal const byte Key = 2;
    internal const byte Attachment = 3;

    /// <summary>The flag of an attachment to be protected; no other is known.</summary>
    internal const byte ProtectedFlag = 1;
}
