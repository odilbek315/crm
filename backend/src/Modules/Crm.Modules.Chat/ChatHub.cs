using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;

namespace Crm.Modules.Chat;

public sealed class ChatConnection(Guid orgId, Guid userId, Guid sessionId)
{
    public Guid Id { get; } = Guid.NewGuid();
    public Guid OrgId { get; } = orgId;
    public Guid UserId { get; } = userId;
    public Guid SessionId { get; } = sessionId;
    /// <summary>Cheklangan navbat: mijoz sekin bo'lsa xotira to'lmaydi, ulanish uziladi.</summary>
    public Channel<string> Outbox { get; } = Channel.CreateBounded<string>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    public CancellationTokenSource Cts { get; } = new();
    public Dictionary<Guid, DateTime> TypingSent { get; } = [];
}

/// <summary>
/// Ulanishlar reestri va tarqatish. Redis sozlangan bo'lsa, xabarlar Redis pub/sub orqali barcha server nusxalariga boradi
/// (yetkazish faqat obuna orqali, takrorlanmaydi); aks holda shu jarayon ichida.
/// </summary>
public sealed class ChatHub(IServiceProvider sp, ChatOptions opts) : IHostedService, Crm.SharedKernel.IRealtime
{
    private static readonly RedisChannel Channel = RedisChannel.Literal("crm:chat");
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, ChatConnection>> _byUser = new();
    private sealed record Envelope(Guid OrgId, Guid[] UserIds, string Json);

    public int ConnectionCount => _byUser.Values.Sum(d => d.Count);

    public bool TryRegister(ChatConnection c)
    {
        var d = _byUser.GetOrAdd(c.UserId, _ => new());
        if (d.Count >= opts.MaxConnectionsPerUser) return false;
        d[c.Id] = c;
        return true;
    }

    public void Unregister(ChatConnection c)
    {
        if (_byUser.TryGetValue(c.UserId, out var d)) { d.TryRemove(c.Id, out _); if (d.IsEmpty) _byUser.TryRemove(c.UserId, out _); }
    }

    public async Task Publish(Guid orgId, IEnumerable<Guid> userIds, string type, object data)
    {
        var json = JsonSerializer.Serialize(new { type, data }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var users = userIds.Distinct().ToArray();
        if (sp.GetService<IConnectionMultiplexer>() is { } redis)
            await redis.GetSubscriber().PublishAsync(Channel, JsonSerializer.Serialize(new Envelope(orgId, users, json)));
        else
            DeliverLocal(orgId, users, json);
    }

    private void DeliverLocal(Guid orgId, Guid[] users, string json)
    {
        foreach (var u in users)
        {
            if (!_byUser.TryGetValue(u, out var conns)) continue;
            foreach (var c in conns.Values.Where(c => c.OrgId == orgId))
                if (!c.Outbox.Writer.TryWrite(json)) c.Cts.Cancel(); // juda sekin mijoz uziladi
        }
    }

    public Task StartAsync(CancellationToken ct)
    {
        if (sp.GetService<IConnectionMultiplexer>() is { } redis)
            redis.GetSubscriber().Subscribe(Channel, (_, v) =>
            {
                try { var e = JsonSerializer.Deserialize<Envelope>((string)v!); if (e is not null) DeliverLocal(e.OrgId, e.UserIds, e.Json); }
                catch (JsonException) { /* begona/buzuq xabar e'tiborsiz */ }
            });
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Foydalanuvchining ushbu korxonadagi barcha ulanishlarini yopadi (a'zolik olib tashlanganda).</summary>
    public void Disconnect(Guid orgId, Guid userId)
    {
        if (_byUser.TryGetValue(userId, out var d)) foreach (var c in d.Values.Where(c => c.OrgId == orgId)) c.Cts.Cancel();
    }

    public static WebSocketCloseStatus Policy => WebSocketCloseStatus.PolicyViolation;
}

/// <summary>Foydalanuvchi bo'yicha sirpanuvchi oyna tezlik cheklovi (xabar yuborish).</summary>
public sealed class ChatRateLimiter(ChatOptions o)
{
    private readonly ConcurrentDictionary<Guid, Queue<DateTime>> _hits = new();

    public bool Allow(Guid user)
    {
        var q = _hits.GetOrAdd(user, _ => new());
        var now = DateTime.UtcNow; var from = now.AddSeconds(-o.SendWindowSeconds);
        lock (q)
        {
            while (q.Count > 0 && q.Peek() < from) q.Dequeue();
            if (q.Count >= o.SendsPerWindow) return false;
            q.Enqueue(now);
            return true;
        }
    }
}
