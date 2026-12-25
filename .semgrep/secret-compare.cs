class Comparisons
{
    void Hits(byte[] mac, byte[] expected, string password, PublicKey key)
    {
        // ruleid: secret-compare
        if (mac.AsSpan().SequenceEqual(expected)) { }
        // ruleid: secret-compare
        if (expected.SequenceEqual(_authenticationTag)) { }
        // ruleid: secret-compare
        if (password == typed) { }
        // ruleid: secret-compare
        if (key.Fingerprint != known) { }
        // ruleid: secret-compare
        if (string.Equals(password, typed, StringComparison.Ordinal)) { }
    }

    void Allowed(byte[] mac, byte[] expected, string password, string name)
    {
        // ok: secret-compare
        if (CryptographicOperations.FixedTimeEquals(mac, expected)) { }
        // ok: secret-compare
        if (password == null) { }
        // ok: secret-compare
        if (mac.Length == expected.Length) { }
        // ok: secret-compare
        if (name.SequenceEqual("KDBX"u8)) { }
        // ok: secret-compare
        if (stage == name) { }
    }
}
