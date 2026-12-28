using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Crm.Infrastructure.Uploads;

/// <summary>
/// Fayllarni saqlashda shifrlash: bo'lakli AES-256-GCM (oqim bilan, butun fayl xotiraga olinmaydi).
/// <code>
/// sarlavha: "CRMF" | versiya (1) | 12 bayt tasodifiy asosiy nonce
/// bo'laklar: 64 KB ochiq matn → shifr matn + 16 bayt teg; oxirgi bo'lak har doim 64 KB dan kichik (bo'sh bo'lishi mumkin)
/// nonce_i = asosiy nonce XOR (oxirgi 8 baytda big-endian i)
/// AAD_i   = chaqiruvchi aad | 8 bayt big-endian i | 1 bayt (oxirgi bo'lak = 1, aks holda 0)
/// </code>
/// Bo'lak raqami va "oxirgi" bayrog'i AAD'da — o'zgartirish, bo'laklarni almashtirish, kesish (oxirgi bo'lak yo'q) va
/// noto'g'ri kalit/AAD hammasi teg xatosi beradi. AAD sifatida saqlash kaliti/fayl ID'si berilsa, bir faylning shifrini
/// boshqasi o'rniga qo'yib bo'lmaydi.
/// </summary>
public static class FileCipher
{
    public const int ChunkSize = 64 * 1024;
    private const int TagSize = 16, NonceSize = 12, HeaderSize = 4 + 1 + NonceSize;
    private const byte Version = 1;
    private static ReadOnlySpan<byte> Magic => "CRMF"u8;

    /// <summary>Ochiq matn uzunligidan shifrlangan fayl uzunligi (saqlashga aniq uzunlik bilan yozish uchun).</summary>
    public static long EncryptedLength(long plainLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(plainLength);
        return HeaderSize + plainLength + TagSize * (plainLength / ChunkSize + 1);
    }

    public static async Task EncryptAsync(Stream plain, Stream output, ReadOnlyMemory<byte> key, ReadOnlyMemory<byte> aad, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plain);
        ArgumentNullException.ThrowIfNull(output);
        CheckKey(key);
        var header = new byte[HeaderSize];
        Magic.CopyTo(header);
        header[4] = Version;
        RandomNumberGenerator.Fill(header.AsSpan(5));
        var baseNonce = header.AsMemory(5, NonceSize);
        await output.WriteAsync(header, ct);

        var pt = new byte[ChunkSize];
        var ctBuf = new byte[ChunkSize + TagSize];
        var nonce = new byte[NonceSize];
        var ad = new byte[aad.Length + 9];
        aad.Span.CopyTo(ad);
        using var gcm = new AesGcm(key.Span, TagSize);
        try
        {
            for (ulong i = 0; ; i++)
            {
                var n = await plain.ReadAtLeastAsync(pt, ChunkSize, throwOnEndOfStream: false, ct);
                var final = n < ChunkSize;
                ChunkParams(baseNonce.Span, i, final, nonce, ad, aad.Length);
                gcm.Encrypt(nonce, pt.AsSpan(0, n), ctBuf.AsSpan(0, n), ctBuf.AsSpan(n, TagSize), ad);
                await output.WriteAsync(ctBuf.AsMemory(0, n + TagSize), ct);
                if (final) break;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pt);
        }
    }

    /// <summary>
    /// Faqat o'qiladigan, oldinga yuradigan (CanSeek=false) oqim. Har bo'lak tegi tekshirilgandan keyingina beriladi;
    /// buzilgan/kesilgan faylda o'qish <see cref="CryptographicException"/> beradi. Qaytgan oqim <paramref name="encrypted"/> ni o'zi yopadi.
    /// </summary>
    public static Stream OpenDecrypt(Stream encrypted, ReadOnlyMemory<byte> key, ReadOnlyMemory<byte> aad)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        CheckKey(key);
        return new DecryptStream(encrypted, key.ToArray(), aad.ToArray());
    }

    private static void CheckKey(ReadOnlyMemory<byte> key)
    {
        if (key.Length != 32) throw new ArgumentException("Kalit 32 bayt (AES-256) bo'lishi kerak", nameof(key));
    }

    private static void ChunkParams(ReadOnlySpan<byte> baseNonce, ulong index, bool final, Span<byte> nonce, Span<byte> ad, int aadLen)
    {
        baseNonce.CopyTo(nonce);
        var ctr = BinaryPrimitives.ReadUInt64BigEndian(nonce[4..]) ^ index;
        BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], ctr);
        BinaryPrimitives.WriteUInt64BigEndian(ad.Slice(aadLen, 8), index);
        ad[aadLen + 8] = final ? (byte)1 : (byte)0;
    }

    private sealed class DecryptStream(Stream inner, byte[] key, byte[] aad) : Stream
    {
        private readonly AesGcm _gcm = new(key, TagSize);
        private readonly byte[] _ct = new byte[ChunkSize + TagSize];
        private readonly byte[] _pt = new byte[ChunkSize];
        private readonly byte[] _nonce = new byte[NonceSize];
        private readonly byte[] _ad = CreateAd(aad);
        private byte[]? _baseNonce;
        private int _ptPos, _ptLen;
        private ulong _index;
        private bool _done, _disposed;

        private static byte[] CreateAd(byte[] aad)
        {
            var ad = new byte[aad.Length + 9];
            aad.CopyTo(ad, 0);
            return ad;
        }

        public override bool CanRead => !_disposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (buffer.IsEmpty) return 0;
            while (_ptPos == _ptLen)
            {
                if (_done) return 0;
                if (_baseNonce is null) { Header(inner.ReadAtLeast(_ct.AsSpan(0, HeaderSize), HeaderSize, throwOnEndOfStream: false)); continue; }
                var off = TakeCarry();
                var n = off + inner.ReadAtLeast(_ct.AsSpan(off), _ct.Length - off, throwOnEndOfStream: false);
                var atEnd = n < _ct.Length || PutCarry(inner.ReadByte());
                Chunk(n, atEnd);
            }
            return Serve(buffer);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => ReadCore(buffer, ct);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadCore(buffer.AsMemory(offset, count), ct).AsTask();

        private async ValueTask<int> ReadCore(Memory<byte> buffer, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (buffer.IsEmpty) return 0;
            while (_ptPos == _ptLen)
            {
                if (_done) return 0;
                if (_baseNonce is null) { Header(await inner.ReadAtLeastAsync(_ct.AsMemory(0, HeaderSize), HeaderSize, throwOnEndOfStream: false, ct)); continue; }
                var off = TakeCarry();
                var n = off + await inner.ReadAtLeastAsync(_ct.AsMemory(off), _ct.Length - off, throwOnEndOfStream: false, ct);
                var atEnd = n < _ct.Length || PutCarry(await inner.ReadAsync(_peek, ct) == 0 ? -1 : _peek[0]);
                Chunk(n, atEnd);
            }
            return Serve(buffer.Span);
        }

        // To'liq bo'lakdan keyin oqim tugaganini bilish uchun 1 bayt oldindan o'qiladi va keyingi bo'lak boshiga qo'yiladi
        private readonly byte[] _peek = new byte[1];
        private int _carry = -1;

        private int TakeCarry()
        {
            if (_carry < 0) return 0;
            _ct[0] = (byte)_carry;
            _carry = -1;
            return 1;
        }

        /// <summary>true — oqim tugadi.</summary>
        private bool PutCarry(int b)
        {
            if (b < 0) return true;
            _carry = b;
            return false;
        }

        private int Serve(Span<byte> buffer)
        {
            var k = Math.Min(buffer.Length, _ptLen - _ptPos);
            _pt.AsSpan(_ptPos, k).CopyTo(buffer);
            _ptPos += k;
            return k;
        }

        private void Header(int n)
        {
            var h = _ct.AsSpan(0, HeaderSize);
            if (n != HeaderSize || !h[..4].SequenceEqual(Magic)) throw new CryptographicException("Shifrlangan fayl sarlavhasi noto'g'ri");
            if (h[4] != Version) throw new CryptographicException("Shifrlangan fayl versiyasi qo'llab-quvvatlanmaydi");
            _baseNonce = h.Slice(5, NonceSize).ToArray();
        }

        private void Chunk(int n, bool atEnd)
        {
            if (n < TagSize) throw new CryptographicException("Shifrlangan fayl kesilgan");
            var full = n == _ct.Length;
            // To'liq bo'lak hech qachon oxirgi emas: undan keyin oqim tugasa — oxirgi bo'lak yo'q (kesilgan)
            if (full && atEnd) throw new CryptographicException("Shifrlangan fayl kesilgan (oxirgi bo'lak yo'q)");
            var final = !full;
            var len = n - TagSize;
            ChunkParams(_baseNonce, _index, final, _nonce, _ad, aad.Length);
            // Teg mos kelmasa AuthenticationTagMismatchException (CryptographicException'dan); ochiq matn bo'lagi berilmaydi
            _gcm.Decrypt(_nonce, _ct.AsSpan(0, len), _ct.AsSpan(len, TagSize), _pt.AsSpan(0, len), _ad);
            _index++;
            _ptPos = 0;
            _ptLen = len;
            _done = final;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _disposed = true;
                CryptographicOperations.ZeroMemory(_pt);
                CryptographicOperations.ZeroMemory(key);
                _gcm.Dispose();
                inner.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                CryptographicOperations.ZeroMemory(_pt);
                CryptographicOperations.ZeroMemory(key);
                _gcm.Dispose();
                await inner.DisposeAsync();
            }
            GC.SuppressFinalize(this);
        }
    }
}
