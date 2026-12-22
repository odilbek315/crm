using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Crm.Infrastructure.Storage;

public sealed class S3Options
{
    /// <summary>Masalan https://s3.example.uz yoki http://minio:9000 (oxirida / siz).</summary>
    public string Endpoint { get; set; } = "";
    public string Bucket { get; set; } = "";
    public string Region { get; set; } = "us-east-1";
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    /// <summary>true: {endpoint}/{bucket}/{key} (MinIO va ko'p S3-mos xizmatlar); false: {bucket}.{host}/{key}.</summary>
    public bool ForcePathStyle { get; set; } = true;
    /// <summary>Bucket ichidagi umumiy prefiks (masalan "crm/"), ixtiyoriy.</summary>
    public string Prefix { get; set; } = "";

    public void Validate()
    {
        if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Storage__S3__Endpoint (http/https) sozlanmagan");
        if (Bucket.Length is < 3 or > 63 || !Bucket.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.'))
            throw new InvalidOperationException("Storage__S3__Bucket noto'g'ri");
        if (string.IsNullOrWhiteSpace(AccessKey) || string.IsNullOrWhiteSpace(SecretKey))
            throw new InvalidOperationException("Storage__S3__AccessKey/SecretKey sozlanmagan");
        if (Prefix.Length > 0) StorageKeys.Validate(Prefix.TrimEnd('/') + "/x");
    }
}

/// <summary>
/// S3-mos saqlash (AWS S3, MinIO, Yandex/UZ provayderlari). Tashqi SDK'siz: AWS Signature V4 bilan oddiy PUT/GET/DELETE va
/// ListObjectsV2. Tana imzolanmaydi (UNSIGNED-PAYLOAD) — shuning uchun endpoint HTTPS bo'lishi tavsiya etiladi.
/// </summary>
public sealed class S3FileStorage(HttpClient http, S3Options o) : IFileStorage
{
    private const string Unsigned = "UNSIGNED-PAYLOAD";
    public string Provider => "s3";

    private string FullKey(string key) { StorageKeys.Validate(key); return (o.Prefix.Length > 0 ? o.Prefix.TrimEnd('/') + "/" : "") + key; }

    private (Uri Uri, string CanonicalUri, string CanonicalQuery) Address(string? key, IEnumerable<KeyValuePair<string, string>>? query = null)
    {
        var ep = new Uri(o.Endpoint.TrimEnd('/'));
        var path = (key is null ? "" : "/" + string.Join('/', key.Split('/').Select(S3Signer.Encode)));
        string host, canonical;
        if (o.ForcePathStyle) { host = ep.Authority; canonical = "/" + o.Bucket + (path.Length > 0 ? path : "/"); }
        else { host = o.Bucket + "." + ep.Authority; canonical = path.Length > 0 ? path : "/"; }
        var q = S3Signer.CanonicalQuery(query ?? []);
        var uri = new Uri($"{ep.Scheme}://{host}{canonical}{(q.Length > 0 ? "?" + q : "")}");
        return (uri, canonical, q);
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string? key, HttpContent? content = null,
        IEnumerable<KeyValuePair<string, string>>? query = null, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead, CancellationToken ct = default)
    {
        var (uri, canonicalUri, canonicalQuery) = Address(key, query);
        var req = new HttpRequestMessage(method, uri) { Content = content };
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}",
            ["x-amz-content-sha256"] = Unsigned,
            ["x-amz-date"] = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture),
        };
        var auth = S3Signer.Authorization(method.Method, canonicalUri, canonicalQuery, headers, Unsigned, o.AccessKey, o.SecretKey, o.Region,
            DateTime.ParseExact(headers["x-amz-date"], "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal));
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", Unsigned);
        req.Headers.TryAddWithoutValidation("x-amz-date", headers["x-amz-date"]);
        req.Headers.TryAddWithoutValidation("Authorization", auth);
        return await http.SendAsync(req, completion, ct);
    }

    private static async Task Ensure(HttpResponseMessage r, string what, CancellationToken ct)
    {
        if (r.IsSuccessStatusCode) return;
        var body = await r.Content.ReadAsStringAsync(ct);
        var code = body.Length > 0 && body.TrimStart().StartsWith('<') ? XDocument.Parse(body).Root?.Element("Code")?.Value : null;
        throw new IOException($"S3 {what}: {(int)r.StatusCode} {code}"); // tafsilot (kalit, imzo) logga chiqmaydi
    }

    public async Task PutAsync(string key, Stream content, long length, string contentType, CancellationToken ct = default)
    {
        var body = new StreamContent(content);
        body.Headers.ContentLength = length;
        body.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        using var r = await Send(HttpMethod.Put, FullKey(key), body, ct: ct);
        await Ensure(r, "put", ct);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        var r = await Send(HttpMethod.Get, FullKey(key), completion: HttpCompletionOption.ResponseHeadersRead, ct: ct);
        if (r.StatusCode == HttpStatusCode.NotFound) { r.Dispose(); return null; }
        try { await Ensure(r, "get", ct); } catch { r.Dispose(); throw; }
        return new ResponseStream(r, await r.Content.ReadAsStreamAsync(ct));
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        using var r = await Send(HttpMethod.Delete, FullKey(key), ct: ct);
        if (r.StatusCode != HttpStatusCode.NotFound) await Ensure(r, "delete", ct);
    }

    public async Task DeletePrefixAsync(string prefix, CancellationToken ct = default)
    {
        if (!prefix.EndsWith('/')) throw new ArgumentException("Prefiks '/' bilan tugashi kerak", nameof(prefix));
        var full = FullKey(prefix.TrimEnd('/') + "/x")[..^1];
        string? token = null;
        do
        {
            var q = new List<KeyValuePair<string, string>> { new("list-type", "2"), new("prefix", full) };
            if (token is not null) q.Add(new("continuation-token", token));
            List<string> keys;
            using (var r = await Send(HttpMethod.Get, null, query: q, ct: ct))
            {
                await Ensure(r, "list", ct);
                var doc = XDocument.Parse(await r.Content.ReadAsStringAsync(ct));
                var ns = doc.Root!.Name.Namespace;
                keys = doc.Root.Elements(ns + "Contents").Select(e => e.Element(ns + "Key")!.Value).ToList();
                token = doc.Root.Element(ns + "IsTruncated")?.Value == "true" ? doc.Root.Element(ns + "NextContinuationToken")?.Value : null;
            }
            foreach (var k in keys.Where(k => k.StartsWith(full, StringComparison.Ordinal)))
            {
                using var d = await Send(HttpMethod.Delete, k, ct: ct);
                if (d.StatusCode != HttpStatusCode.NotFound) await Ensure(d, "delete", ct);
            }
        } while (token is not null);
    }

    /// <summary>Javob oqimi yopilganda HTTP javobi ham yopiladi.</summary>
    private sealed class ResponseStream(HttpResponseMessage r, Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) { inner.Dispose(); r.Dispose(); } base.Dispose(disposing); }
    }
}

/// <summary>AWS Signature Version 4 (S3). Alohida — AWS hujjatidagi namunalar bilan unit-testlanadi.</summary>
public static class S3Signer
{
    /// <summary>RFC 3986: faqat A-Z a-z 0-9 - _ . ~ qochirilmaydi.</summary>
    public static string Encode(string s)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            var c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~') sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static string CanonicalQuery(IEnumerable<KeyValuePair<string, string>> q) =>
        string.Join('&', q.Select(kv => (K: Encode(kv.Key), V: Encode(kv.Value))).OrderBy(x => x.K, StringComparer.Ordinal).ThenBy(x => x.V, StringComparer.Ordinal).Select(x => $"{x.K}={x.V}"));

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
    private static string Hex(byte[] b) => Convert.ToHexStringLower(b);

    /// <summary>"Authorization" sarlavhasi qiymati. headers — kichik harfli nom → qiymat (host va x-amz-* kiritilgan bo'lishi kerak).</summary>
    public static string Authorization(string method, string canonicalUri, string canonicalQuery, SortedDictionary<string, string> headers,
        string payloadHash, string accessKey, string secretKey, string region, DateTime utc)
    {
        var date = utc.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var amzDate = utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var signed = string.Join(';', headers.Keys);
        var canonicalHeaders = string.Concat(headers.Select(h => $"{h.Key}:{h.Value.Trim()}\n"));
        var canonicalRequest = $"{method}\n{canonicalUri}\n{canonicalQuery}\n{canonicalHeaders}\n{signed}\n{payloadHash}";
        var scope = $"{date}/{region}/s3/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)))}";
        var key = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date), region), "s3"), "aws4_request");
        return $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders={signed}, Signature={Hex(Hmac(key, toSign))}";
    }
}
