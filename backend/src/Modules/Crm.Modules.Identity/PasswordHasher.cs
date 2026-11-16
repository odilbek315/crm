using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace Crm.Modules.Identity;

public sealed class PasswordHasher(AuthOptions o)
{
    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var h = Compute(password, salt, o.Argon2MemoryKiB, o.Argon2Iterations, o.Argon2Parallelism);
        return $"$argon2id$v=19$m={o.Argon2MemoryKiB},t={o.Argon2Iterations},p={o.Argon2Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(h)}";
    }

    public bool Verify(string password, string stored)
    {
        try
        {
            var parts = stored.Split('$', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 5 || parts[0] != "argon2id") return false;
            var prm = parts[2].Split(',').Select(x => int.Parse(x[2..])).ToArray();
            var salt = Convert.FromBase64String(parts[3]);
            var expected = Convert.FromBase64String(parts[4]);
            var actual = Compute(password, salt, prm[0], prm[1], prm[2], expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (Exception) { return false; }
    }

    private static byte[] Compute(string pw, byte[] salt, int mem, int iter, int par, int len = 32)
    {
        using var a = new Argon2id(Encoding.UTF8.GetBytes(pw)) { Salt = salt, MemorySize = mem, Iterations = iter, DegreeOfParallelism = par };
        return a.GetBytes(len);
    }
}
