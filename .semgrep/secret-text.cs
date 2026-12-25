// ruleid: secret-text
record Login(string User, string Password);

// ok: secret-text
record Login2(string User, bool HasPassword);

class Texts
{
    void Hits(ILogger log, Exception e, string password, Secret secret)
    {
        // ruleid: secret-text
        log.LogDebug("Logging in with {Value}", password);
        // ruleid: secret-text
        log.LogError(e, "Failed for {User}: {Value}", user, _answers);
        // ruleid: secret-text
        Console.Error.WriteLine(login.Passphrase);
        // ruleid: secret-text
        throw new InvalidOperationException($"The file refused {password}.");
        // ruleid: secret-text
        throw new DatabaseException(Failure.Other, password);
        // ruleid: secret-text
        var text = secret.ToString();
        // ruleid: secret-text
        var copy = new string(password.AsSpan());
        // ruleid: secret-text
        var copy2 = new string(secret.Span);
    }

    void Allowed(ILogger log, Exception e, string password)
    {
        // ok: secret-text
        log.LogWarning("Wrong passphrase for {Path}, attempt {Attempt}", path, attempt);
        // ok: secret-text
        throw new ArgumentException("The password is empty.", nameof(password));
        // ok: secret-text
        throw new InvalidOperationException($"No password for {user}.");
        // ok: secret-text
        log.LogError(e, "Login failed");
    }
}
