namespace QKeyhold.Core.Databases;

/// <summary>Why a file was not opened.</summary>
public enum DatabaseError
{
    /// <summary>The file does not start like a KeePass database.</summary>
    NotADatabase,

    /// <summary>A database of KeePass 1.x (KDB) or of a preliminary KeePass 2.x.</summary>
    OlderFormat,

    /// <summary>A KDBX version this program does not read.</summary>
    UnsupportedVersion,

    /// <summary>Encrypted with an algorithm this program does not have.</summary>
    UnsupportedCipher,

    /// <summary>Compressed with an algorithm this program does not have.</summary>
    UnsupportedCompression,

    /// <summary>A key derivation, or a parameter of one, this program does not have.</summary>
    UnsupportedKeyDerivation,

    /// <summary>Protected values are encrypted with an algorithm this program does not have.</summary>
    UnsupportedInnerCipher,

    /// <summary>The unencrypted start of the file is damaged.</summary>
    DamagedHeader,

    /// <summary>
    /// KDBX 4: the header is intact and the key does not fit it. Someone who changed the header and
    /// its checksum on purpose causes the same.
    /// </summary>
    WrongKey,

    /// <summary>KDBX 3.1: a wrong key or a damaged file; the format does not tell which.</summary>
    WrongKeyOrDamaged,

    /// <summary>The key fits and the encrypted part is damaged.</summary>
    DamagedContent,

    /// <summary>The file ends too early, or a damaged length says so.</summary>
    Truncated,

    /// <summary>Undamaged, as far as the format shows, and not as the format demands.</summary>
    InvalidContent,

    /// <summary>The content is beyond a size or count this program reads.</summary>
    TooLarge,

    /// <summary>The computer has too little free memory to open it.</summary>
    NotEnoughMemory,

    /// <summary>The key file is a KeePass key file with a damaged or unknown content.</summary>
    DamagedKeyFile,

    /// <summary>The key file is XML and larger than any KeePass key file.</summary>
    KeyFileTooLarge,

    /// <summary>There is neither a password nor a key file.</summary>
    NoCredentials,

    /// <summary>The password holds half of a character, so it has no form in UTF-8.</summary>
    UnpairedSurrogate,
}
