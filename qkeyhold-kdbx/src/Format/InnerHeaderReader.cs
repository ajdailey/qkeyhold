using System.Buffers.Binary;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Format;

/// <summary>The inner header of KDBX 4.</summary>
/// <param name="Kind">The cipher of the protected values.</param>
/// <param name="Cipher">Its key stream at the start; the receiver disposes it.</param>
/// <param name="Attachments">The contents of the attachments by number.</param>
/// <param name="Unknown">Fields this program does not know.</param>
internal sealed record InnerHeader(
    InnerCipherKind Kind,
    StreamCipher Cipher,
    Dictionary<int, SecretValue> Attachments,
    List<UnknownInnerField> Unknown
);

/// <summary>Reads the decrypted fields that stand before the document in KDBX 4.</summary>
internal static class InnerHeaderReader
{
    private const byte End = 0;
    private const byte Cipher = 1;
    private const byte Key = 2;
    private const byte Attachment = 3;

    /// <summary>The flag of an attachment to be protected; no other is known.</summary>
    private const byte ProtectedFlag = 1;

    /// <summary>Reads the fields.</summary>
    /// <param name="content">The decrypted and expanded content.</param>
    /// <param name="pool">Keeps the attachments and the unknown fields.</param>
    /// <param name="budget">Bounds their number and memory.</param>
    /// <param name="findings">Learns of unknown fields and flags.</param>
    /// <param name="cancel">Ends the reading.</param>
    internal static InnerHeader Read(
        Stream content,
        SecretPool pool,
        Budget budget,
        Findings findings,
        CancellationToken cancel
    )
    {
        var source = new ByteReader(content, cancel);
        var attachments = new Dictionary<int, SecretValue>();
        var unknown = new List<UnknownInnerField>();
        InnerCipherKind? kind = null;
        using var key = new SecretBuffer();
        using var value = new SecretBuffer();
        byte id;
        do
        {
            id = source.ReadByte();
            var size = source.ReadInt32();
            Demand(size >= 0);
            var isAttachment = id == Attachment;
            byte flags = 0;
            if (isAttachment)
            {
                Demand(size > 0);
                flags = source.ReadByte();
                size--;
            }
            value.Clear();
            source.Read(value, size);
            switch (id)
            {
                case End:
                    Demand(size == 0);
                    break;
                case Cipher:
                    Demand(kind is null && size == sizeof(int));
                    kind = (InnerCipherKind)BinaryPrimitives.ReadInt32LittleEndian(value.Span);
                    break;
                case Key:
                    Demand(key.Length == 0 && size > 0);
                    value.Span.CopyTo(key.GetSpan(size));
                    key.Advance(size);
                    break;
                case Attachment:
                    if ((flags & ~ProtectedFlag) != 0)
                    {
                        findings.Add(ReadOnlyReason.UnknownInnerHeaderItem);
                    }
                    budget.Retain(ModelSize.AttachmentPlace);
                    attachments.Add(
                        attachments.Count,
                        pool.Take(value, (flags & ProtectedFlag) != 0)
                    );
                    budget.CheckObjects(attachments.Count);
                    break;
                default:
                    findings.Add(ReadOnlyReason.UnknownInnerHeaderItem);
                    budget.Retain(ModelSize.UnknownPart);
                    unknown.Add(new UnknownInnerField(id, pool.Take(value, false)));
                    budget.CheckObjects(unknown.Count);
                    break;
            }
        } while (id != End);
        Demand(kind is not null && key.Length > 0);
        return new InnerHeader(
            kind!.Value,
#pragma warning disable CA2000 // The receiver disposes the key stream with the inner header.
            InnerCipher.Start(kind.Value, key.Span),
#pragma warning restore CA2000
            attachments,
            unknown
        );
    }

    private static void Demand(bool valid)
    {
        if (!valid)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
    }
}
