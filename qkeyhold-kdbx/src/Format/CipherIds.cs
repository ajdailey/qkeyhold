using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.Format;

/// <summary>The numbers of the ciphers in the file.</summary>
internal static class CipherIds
{
    private static readonly Guid _aes256 = new("31C1F2E6-BF71-4350-BE58-05216AFC5AFF");
    private static readonly Guid _chaCha20 = new("D6038A2B-8B6F-4CB5-A524-339A31DBB59A");

    internal static Guid Of(DatabaseCipher cipher) =>
        cipher == DatabaseCipher.Aes256 ? _aes256 : _chaCha20;

    /// <summary>Returns the cipher of a number, or null.</summary>
    internal static DatabaseCipher? Find(Guid id) =>
        id == _aes256 ? DatabaseCipher.Aes256
        : id == _chaCha20 ? DatabaseCipher.ChaCha20
        : null;
}
