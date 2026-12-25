using QKeyhold.Core.Security;

namespace QKeyhold.Core.Tests.Security;

public sealed class SecretTextTests
{
    [Fact]
    public void Disposing_clears_the_text()
    {
        var secret = new SecretText("mock-password");
        var span = secret.Span;
        Assert.Equal("mock-password", span);

        secret.Dispose();
        secret.Dispose();

        Assert.False(span.ContainsAnyExcept('\0'));
        Assert.Throws<ObjectDisposedException>(() => secret.Span.Length);
    }

    [Fact]
    public void Its_text_form_does_not_tell_it()
    {
        using var secret = new SecretText("mock-password");

        Assert.Equal("(secret)", $"{secret}");
    }
}
