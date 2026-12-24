using System.Globalization;
using System.Text;
using Crm.Infrastructure.Storage;
using Xunit;

namespace Crm.UnitTests;

public class FileStorageTests
{
    // AWS hujjatidagi namuna: "GET Object" (examplebucket/test.txt, Range: bytes=0-9)
    [Fact]
    public void S3_signature_matches_aws_documentation_example()
    {
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = "examplebucket.s3.amazonaws.com",
            ["range"] = "bytes=0-9",
            ["x-amz-content-sha256"] = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            ["x-amz-date"] = "20130524T000000Z",
        };
        var auth = S3Signer.Authorization("GET", "/test.txt", "", headers, headers["x-amz-content-sha256"],
            "AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "us-east-1",
            DateTime.ParseExact("20130524T000000Z", "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal));
        Assert.Equal("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20130524/us-east-1/s3/aws4_request, " +
                     "SignedHeaders=host;range;x-amz-content-sha256;x-amz-date, " +
                     "Signature=f0e8bdb87c964420e857bd35b5d6ed310bd44f0170aba48dd91039c6036bdb41", auth);
    }

    [Fact]
    public void S3_canonical_query_is_sorted_and_encoded()
    {
        Assert.Equal("list-type=2&prefix=orgs%2Fab%2F", S3Signer.CanonicalQuery([new("prefix", "orgs/ab/"), new("list-type", "2")]));
        Assert.Equal("a%20b~-_.", S3Signer.Encode("a b~-_."));
    }

    [Theory]
    [InlineData("../etc/passwd")]
    [InlineData("orgs/../x")]
    [InlineData("/abs")]
    [InlineData("Orgs/UPPER")]
    [InlineData("orgs//x")]
    [InlineData("")]
    public void Invalid_keys_are_rejected(string key) => Assert.Throws<ArgumentException>(() => StorageKeys.Validate(key));

    [Fact]
    public async Task Local_storage_roundtrip_and_prefix_delete()
    {
        var root = Path.Combine(Path.GetTempPath(), "crm-unit-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = new LocalFileStorage(root);
            var org = Guid.NewGuid();
            var key = StorageKeys.NewDocument(org);
            var bytes = Encoding.UTF8.GetBytes("salom");
            await s.PutAsync(key, new MemoryStream(bytes), bytes.Length, "text/plain");
            await using (var r = await s.OpenReadAsync(key))
            {
                Assert.NotNull(r);
                using var ms = new MemoryStream(); await r!.CopyToAsync(ms);
                Assert.Equal(bytes, ms.ToArray());
            }
            Assert.Null(await s.OpenReadAsync(StorageKeys.NewDocument(org)));
            await s.DeletePrefixAsync(StorageKeys.OrgPrefix(org));
            Assert.Null(await s.OpenReadAsync(key));
            await s.DeleteAsync(key); // yo'q fayl — xato emas
            Assert.Throws<ArgumentException>(() => { _ = s.OpenReadAsync("../../x"); });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
