using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Crm.Infrastructure.Uploads;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Crm.UnitTests;

/// <summary>Jarayon ichidagi soxta clamd: zINSTREAM/zPING protokolini tekshiradi va berilgan javobni qaytaradi.</summary>
public sealed class FakeClamd : IAsyncDisposable
{
    private readonly TcpListener _l = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;
    /// <summary>Qabul qilingan ma'lumotga qarab javob; null — javob bermay kutib turish.</summary>
    public Func<byte[], string?> Reply = _ => "stream: OK";
    public string? LastCommand;
    public byte[] LastData = [];
    public List<int> ChunkSizes { get; } = [];

    public FakeClamd()
    {
        _l.Start();
        _loop = Task.Run(Loop);
    }

    private async Task Loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _l.AcceptTcpClientAsync(_stop.Token); } catch { return; }
            _ = Task.Run(() => Handle(c));
        }
    }

    private async Task Handle(TcpClient c)
    {
        using var _ = c;
        var s = c.GetStream();
        var cmd = new StringBuilder();
        int b;
        while ((b = s.ReadByte()) > 0) cmd.Append((char)b);
        LastCommand = cmd.ToString();
        if (LastCommand == "zPING") { await s.WriteAsync("PONG\0"u8.ToArray()); return; }
        if (LastCommand != "zINSTREAM") { await s.WriteAsync("UNKNOWN COMMAND\0"u8.ToArray()); return; }
        var data = new MemoryStream();
        var len = new byte[4];
        lock (ChunkSizes) ChunkSizes.Clear();
        while (true)
        {
            await s.ReadExactlyAsync(len);
            var n = BinaryPrimitives.ReadInt32BigEndian(len);
            if (n == 0) break;
            lock (ChunkSizes) ChunkSizes.Add(n);
            var chunk = new byte[n];
            await s.ReadExactlyAsync(chunk);
            data.Write(chunk);
        }
        LastData = data.ToArray();
        var r = Reply(LastData);
        if (r is null) { await Task.Delay(Timeout.Infinite, _stop.Token).ContinueWith(_ => { }); return; }
        await s.WriteAsync(Encoding.UTF8.GetBytes(r + "\0"));
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _l.Stop();
        try { await _loop; } catch { }
    }
}

public class ClamAvScannerTests
{
    private static ClamAvScanner Scanner(int port, int timeout = 5) =>
        new(new AntivirusOptions { Host = "127.0.0.1", Port = port, TimeoutSeconds = timeout }, NullLogger<ClamAvScanner>.Instance);

    [Fact]
    public async Task Streams_file_in_length_prefixed_chunks_and_reads_ok()
    {
        await using var d = new FakeClamd();
        var data = new byte[200_000];
        new Random(3).NextBytes(data);
        var r = await Scanner(d.Port).ScanAsync(new MemoryStream(data), CancellationToken.None);
        Assert.Equal(ScanStatus.Clean, r.Status);
        Assert.Equal("zINSTREAM", d.LastCommand);
        Assert.Equal(data, d.LastData);
        Assert.All(d.ChunkSizes, n => Assert.InRange(n, 1, 64 * 1024));
        Assert.True(d.ChunkSizes.Count >= 4);
    }

    [Fact]
    public async Task Found_reply_gives_signature()
    {
        await using var d = new FakeClamd { Reply = b => Encoding.ASCII.GetString(b).Contains("EICAR") ? "stream: Eicar-Test-Signature FOUND" : "stream: OK" };
        var r = await Scanner(d.Port).ScanAsync(new MemoryStream("xx EICAR xx"u8.ToArray()), CancellationToken.None);
        Assert.Equal(new ScanResult(ScanStatus.Infected, "Eicar-Test-Signature"), r);
        Assert.Equal(ScanStatus.Clean, (await Scanner(d.Port).ScanAsync(new MemoryStream([1, 2, 3]), CancellationToken.None)).Status);
        Assert.Equal(ScanStatus.Clean, (await Scanner(d.Port).ScanAsync(new MemoryStream([]), CancellationToken.None)).Status); // bo'sh fayl
    }

    [Theory]
    [InlineData("INSTREAM size limit exceeded. ERROR")]
    [InlineData("stream: Can't allocate memory ERROR")]
    [InlineData("")]
    [InlineData("stream: FOUNDX")]
    [InlineData("garbage")]
    public async Task Error_or_unexpected_reply_is_error(string reply)
    {
        await using var d = new FakeClamd { Reply = _ => reply };
        Assert.Equal(ScanStatus.Error, (await Scanner(d.Port).ScanAsync(new MemoryStream([1]), CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Unreachable_and_timeout_are_errors_not_exceptions()
    {
        int port;
        using (var tmp = new TcpListener(IPAddress.Loopback, 0)) { tmp.Start(); port = ((IPEndPoint)tmp.LocalEndpoint).Port; } // endi hech kim tinglamaydi
        Assert.Equal(new ScanResult(ScanStatus.Error, "unreachable"), await Scanner(port).ScanAsync(new MemoryStream([1]), CancellationToken.None));
        Assert.False(await Scanner(port).PingAsync(CancellationToken.None));

        await using var d = new FakeClamd { Reply = _ => null };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(new ScanResult(ScanStatus.Error, "timeout"), await Scanner(d.Port, timeout: 1).ScanAsync(new MemoryStream([1]), CancellationToken.None));
        Assert.InRange(sw.Elapsed.TotalSeconds, 0.5, 10);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        await using var d = new FakeClamd { Reply = _ => null };
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Scanner(d.Port, timeout: 30).ScanAsync(new MemoryStream([1]), cts.Token));
    }

    [Fact]
    public async Task Ping_reads_pong()
    {
        await using var d = new FakeClamd();
        Assert.True(await Scanner(d.Port).PingAsync(CancellationToken.None));
        Assert.Equal("zPING", d.LastCommand);
    }

    /// <summary>Haqiqiy clamd bilan (ixtiyoriy): CRM_CLAMAV_PORT=3310 ./scripts/dotnet.sh test ... — aks holda o'tkazib yuboriladi.</summary>
    [Fact]
    public async Task Real_clamd_detects_eicar_when_available()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("CRM_CLAMAV_PORT"), out var port)) return;
        var s = Scanner(port, timeout: 60);
        Assert.True(await s.PingAsync(CancellationToken.None));
        var eicar = "X5O!P%@AP[4\\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*"u8.ToArray();
        var r = await s.ScanAsync(new MemoryStream(eicar), CancellationToken.None);
        Assert.Equal(ScanStatus.Infected, r.Status);
        Assert.Contains("Eicar", r.Signature);
        Assert.Equal(ScanStatus.Clean, (await s.ScanAsync(new MemoryStream("oddiy matn"u8.ToArray()), CancellationToken.None)).Status);
        var big = new byte[31 * 1024 * 1024]; // StreamMaxLength 30M dan katta — clamd ERROR → Error (fail-closed)
        Assert.Equal(ScanStatus.Error, (await s.ScanAsync(new MemoryStream(big), CancellationToken.None)).Status);
    }
}

public class UploadGuardTests
{
    private sealed class Scripted(Func<Stream, ScanResult> f) : IMalwareScanner
    {
        public int Calls;
        public Task<ScanResult> ScanAsync(Stream content, CancellationToken ct) { Calls++; return Task.FromResult(f(content)); }
        public Task<bool> PingAsync(CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class Capture : ILogger<UploadGuard>
    {
        public readonly List<string> Lines = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> f)
        {
            lock (Lines) Lines.Add(f(state, e) + " | " + string.Join(";", state as IEnumerable<KeyValuePair<string, object?>> ?? []));
        }
    }

    [Fact]
    public async Task Logs_never_contain_file_or_entry_names()
    {
        var log = new Capture();
        var results = new Queue<ScanResult>([new(ScanStatus.Infected, "Eicar-Test-Signature"), new(ScanStatus.Error, "unreachable")]);
        var g = new UploadGuard(FileInspector.Default, new Scripted(_ => results.Dequeue()), new AntivirusOptions(), new UploadSafetyOptions(), log);
        var zip = ZipCraft.Real(false, ("shaxsiy/Pasport-Aliyev.exe", [0x4D, 0x5A]));
        Assert.False((await g.CheckAsync(new MemoryStream(zip), "Oila-rasmlari.zip", CancellationToken.None)).Allowed);
        Assert.False((await g.CheckAsync(new MemoryStream("x"u8.ToArray()), "Maxfiy-hisob.xlsm", CancellationToken.None)).Allowed);
        Assert.False((await g.CheckAsync(new MemoryStream("x"u8.ToArray()), "Shartnoma-Karimov.pdf", CancellationToken.None)).Allowed); // virus
        Assert.False((await g.CheckAsync(new MemoryStream("x"u8.ToArray()), "Bemor-tashxisi.txt", CancellationToken.None)).Allowed); // AV ishlamaydi
        Assert.Equal(4, log.Lines.Count);
        var all = string.Join("\n", log.Lines);
        foreach (var secret in new[] { "Pasport", "Aliyev", "shaxsiy", "Oila", "Maxfiy", "Shartnoma", "Karimov", "Bemor", "tashxisi" })
            Assert.DoesNotContain(secret, all, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".zip", all);
        Assert.Contains(".xlsm", all);
        Assert.Contains("Eicar-Test-Signature", all);
        Assert.Contains("archive_blocked", all);
    }

    [Theory]
    [InlineData("a.PDF", ".pdf")]
    [InlineData("arxiv.tar.gz", ".gz")]
    [InlineData("nom.ex e", null)]
    [InlineData("rasm.jpg<script>", null)]
    [InlineData("hech", null)]
    [InlineData("juda.uzunkengaytma123", null)]
    public void Log_extension_is_short_and_safe(string name, string? expected) => Assert.Equal(expected, UploadGuard.LogExtension(name));

    private static (UploadGuard, Scripted) Guard(Func<Stream, ScanResult> f, string mode = "required")
    {
        var sc = new Scripted(f);
        return (new UploadGuard(FileInspector.Default, sc, new AntivirusOptions { Mode = mode }, new UploadSafetyOptions(), NullLogger<UploadGuard>.Instance), sc);
    }

    [Fact]
    public async Task Clean_file_passes_and_stream_is_rewound()
    {
        var (g, sc) = Guard(s => { Assert.Equal(0, s.Position); s.ReadByte(); return ScanResult.Clean; });
        var ms = new MemoryStream("%PDF-1.4"u8.ToArray()) { Position = 3 };
        Assert.Equal(UploadVerdict.Ok, await g.CheckAsync(ms, "a.pdf", CancellationToken.None));
        Assert.Equal(0, ms.Position);
        Assert.Equal(1, sc.Calls);
    }

    [Fact]
    public async Task Malware_signature_becomes_detail()
    {
        var (g, _) = Guard(_ => new ScanResult(ScanStatus.Infected, "Win.Trojan.Agent-1\u202E"));
        var v = await g.CheckAsync(new MemoryStream([1]), "a.txt", CancellationToken.None);
        Assert.Equal(new UploadVerdict(false, UploadRejection.Malware, "malware_detected", "Win.Trojan.Agent-1_"), v);
    }

    [Fact]
    public async Task Scanner_error_or_exception_fails_closed()
    {
        var (g, _) = Guard(_ => new ScanResult(ScanStatus.Error, "unreachable"));
        Assert.Equal(UploadRejection.ScanUnavailable, (await g.CheckAsync(new MemoryStream([1]), "a.txt", CancellationToken.None)).Rejection);
        var (g2, _) = Guard(_ => throw new InvalidOperationException("boom"));
        var v = await g2.CheckAsync(new MemoryStream([1]), "a.txt", CancellationToken.None);
        Assert.Equal(("scan_unavailable", false), (v.Code, v.Allowed));
    }

    [Fact]
    public async Task Inspector_rejection_skips_scanner_and_off_mode_skips_scanning()
    {
        var (g, sc) = Guard(_ => ScanResult.Clean);
        Assert.Equal(UploadRejection.Executable, (await g.CheckAsync(new MemoryStream([0x4D, 0x5A, 0, 0]), "invoice.pdf", CancellationToken.None)).Rejection);
        Assert.Equal(0, sc.Calls);
        var (off, sc2) = Guard(_ => new ScanResult(ScanStatus.Infected, "x"), mode: "off");
        Assert.True((await off.CheckAsync(new MemoryStream([1]), "a.txt", CancellationToken.None)).Allowed);
        Assert.Equal(0, sc2.Calls);
        Assert.Equal(UploadRejection.Executable, (await off.CheckAsync(new MemoryStream("#!/bin/sh"u8.ToArray()), "a.txt", CancellationToken.None)).Rejection); // ichki tekshiruv o'chmaydi
    }

    [Theory]
    [InlineData("hisob.xlsm", UploadRejection.Macro, ".xlsm")]
    [InlineData("Shablon.DOTM", UploadRejection.Macro, ".dotm")]
    [InlineData("disk.iso", UploadRejection.ArchiveBlockedContent, ".iso")]
    [InlineData("disk.vhd.", UploadRejection.ArchiveBlockedContent, ".vhd")]
    [InlineData("sozlama.reg", UploadRejection.ArchiveBlockedContent, ".reg")]
    [InlineData("yordam.chm", UploadRejection.ArchiveBlockedContent, ".chm")]
    public async Task Blocked_top_level_extension_is_rejected_even_with_harmless_content(string name, UploadRejection r, string detail)
    {
        var (g, sc) = Guard(_ => ScanResult.Clean);
        var v = await g.CheckAsync(new MemoryStream("oddiy matn"u8.ToArray()), name, CancellationToken.None);
        Assert.Equal((r, detail), (v.Rejection, v.Detail));
        Assert.Equal(0, sc.Calls);
        Assert.True((await g.CheckAsync(new MemoryStream("oddiy matn"u8.ToArray()), "hisob.xlsx.txt", CancellationToken.None)).Allowed);
    }

    [Fact]
    public async Task Opaque_archives_need_antivirus()
    {
        byte[] rar = [.. "Rar!\x1A\x07\x01\x00"u8.ToArray(), .. new byte[100]];
        var (on, sc) = Guard(_ => ScanResult.Clean);
        Assert.True((await on.CheckAsync(new MemoryStream(rar), "arxiv.rar", CancellationToken.None)).Allowed);
        Assert.Equal(1, sc.Calls); // ichini faqat ClamAV ko'radi
        var (off, _) = Guard(_ => ScanResult.Clean, mode: "off");
        var v = await off.CheckAsync(new MemoryStream(rar), "arxiv.rar", CancellationToken.None);
        Assert.Equal((UploadRejection.ArchiveBlockedContent, "uninspectable"), (v.Rejection, v.Detail));
    }

    [Fact]
    public void Unknown_mode_fails_fast()
    {
        Assert.Throws<InvalidOperationException>(() => new AntivirusOptions { Mode = "maybe" }.ParsedMode);
        Assert.Equal(AntivirusMode.Off, new AntivirusOptions { Mode = " OFF " }.ParsedMode);
    }
}
