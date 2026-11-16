using Crm.Modules.Identity;
using Xunit;

namespace Crm.UnitTests;

public class PasswordHasherTests
{
    private readonly PasswordHasher _h = new(new AuthOptions());

    [Fact]
    public void Hash_verifies_and_is_salted()
    {
        var a = _h.Hash("correct-horse-battery");
        var b = _h.Hash("correct-horse-battery");
        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", a);
        Assert.NotEqual(a, b);
        Assert.True(_h.Verify("correct-horse-battery", a));
        Assert.False(_h.Verify("wrong-password", a));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plaintext")]
    [InlineData("$argon2id$v=19$m=1,t=1,p=1$bad$bad")]
    public void Garbage_hash_never_verifies_and_never_throws(string stored) => Assert.False(_h.Verify("x", stored));
}
