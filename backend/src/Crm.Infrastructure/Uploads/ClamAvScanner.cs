using System.Buffers;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Crm.Infrastructure.Uploads;

public enum ScanStatus { Clean, Infected, Error }

/// <summary>Antivirus natijasi. Signature — topilgan imzo nomi (Infected) yoki xato tavsifi (Error, faqat log uchun).</summary>
public sealed record ScanResult(ScanStatus Status, string? Signature)
{
    public static ScanResult Clean { get; } = new(ScanStatus.Clean, null);
}

/// <summary>Antivirus skaneri. Xatoda istisno o'rniga <see cref="ScanStatus.Error"/> qaytarishi kerak (chaqiruvchi bekor qilmagan bo'lsa).</summary>
public interface IMalwareScanner
{
    /// <summary>content joriy joyidan oxirigacha yuboriladi.</summary>
    Task<ScanResult> ScanAsync(Stream content, CancellationToken ct);
    Task<bool> PingAsync(CancellationToken ct);
}

/// <summary>
/// ClamAV clamd bilan TCP orqali: <c>zINSTREAM</c> (4 baytli big-endian uzunlik + bo'lak, oxirida 0 uzunlik),
/// javob <c>stream: OK</c> / <c>stream: &lt;imzo&gt; FOUND</c> / <c>... ERROR</c>. Har tekshiruv — alohida ulanish (oqimlar bo'yicha xavfsiz).
/// </summary>
public sealed class ClamAvScanner(AntivirusOptions opt, ILogger<ClamAvScanner> log) : IMalwareScanner
{
    private const int ChunkSize = 64 * 1024;
    private const int MaxReply = 4096;

    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, opt.TimeoutSeconds)));
        var buf = ArrayPool<byte>.Shared.Rent(ChunkSize + 4);
        try
        {
            using var tcp = new TcpClient { NoDelay = true };
            await tcp.ConnectAsync(opt.Host, opt.Port, timeout.Token);
            await using var net = tcp.GetStream();
            await net.WriteAsync("zINSTREAM\0"u8.ToArray(), timeout.Token);
            try
            {
                int n;
                while ((n = await content.ReadAsync(buf.AsMemory(4, ChunkSize), timeout.Token)) > 0)
                {
                    BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)n);
                    await net.WriteAsync(buf.AsMemory(0, n + 4), timeout.Token);
                }
                BinaryPrimitives.WriteUInt32BigEndian(buf, 0);
                await net.WriteAsync(buf.AsMemory(0, 4), timeout.Token);
                await net.FlushAsync(timeout.Token);
            }
            catch (IOException e)
            {
                // clamd chegaradan oshganda ("INSTREAM size limit exceeded") javob yozib ulanishni yopadi — javobni o'qishga urinamiz
                log.LogWarning(e, "ClamAV'ga yuborishda ulanish uzildi");
            }
            var reply = await ReadReply(net, timeout.Token);
            return Parse(reply);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is OperationCanceledException or SocketException or IOException or ObjectDisposedException)
        {
            log.LogError(e, "ClamAV'ga ulanib bo'lmadi yoki javob kelmadi ({Host}:{Port})", opt.Host, opt.Port);
            return new ScanResult(ScanStatus.Error, e is OperationCanceledException ? "timeout" : "unreachable");
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    public async Task<bool> PingAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(opt.TimeoutSeconds, 1, 10)));
        try
        {
            using var tcp = new TcpClient { NoDelay = true };
            await tcp.ConnectAsync(opt.Host, opt.Port, timeout.Token);
            await using var net = tcp.GetStream();
            await net.WriteAsync("zPING\0"u8.ToArray(), timeout.Token);
            return await ReadReply(net, timeout.Token) == "PONG";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is OperationCanceledException or SocketException or IOException or ObjectDisposedException) { return false; }
    }

    /// <summary>NUL yoki ulanish yopilguncha, ko'pi bilan 4 KB.</summary>
    private static async Task<string> ReadReply(NetworkStream net, CancellationToken ct)
    {
        var buf = new byte[MaxReply];
        var len = 0;
        while (len < buf.Length)
        {
            var n = await net.ReadAsync(buf.AsMemory(len), ct);
            if (n == 0) break;
            var z = Array.IndexOf(buf, (byte)0, len, n);
            len += n;
            if (z >= 0) { len = z; break; }
        }
        return Encoding.UTF8.GetString(buf, 0, len).Trim('\0', '\n', '\r', ' ');
    }

    /// <summary>clamd javobi: "stream: OK", "stream: Eicar-Signature FOUND", "INSTREAM size limit exceeded. ERROR" va h.k.</summary>
    internal static ScanResult Parse(string reply)
    {
        const string prefix = "stream: ";
        if (reply == prefix + "OK") return ScanResult.Clean;
        if (reply.StartsWith(prefix, StringComparison.Ordinal) && reply.EndsWith(" FOUND", StringComparison.Ordinal))
        {
            var sig = reply[prefix.Length..^" FOUND".Length].Trim();
            return new ScanResult(ScanStatus.Infected, sig.Length > 0 ? sig : "unknown");
        }
        return new ScanResult(ScanStatus.Error, reply.Length == 0 ? "empty reply" : reply.Length > 200 ? reply[..200] : reply);
    }
}
