using System.Net;
using System.Text.Json;
using Crm.SharedKernel;
using Xunit;

namespace Crm.IntegrationTests;

public class NotificationTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> UserId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();

    async Task<(ApiClient C, Guid UserId)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "M", password = IdentityTests.Pw })).StatusCode);
        return (c, await UserId(c));
    }

    [Fact]
    public async Task Assigning_a_task_notifies_only_the_assignee_and_can_be_marked_read()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (sales, salesId) = await AddMember(owner, SystemRoles.Sales);
        // o'ziga tayinlash — bildirishnoma yo'q
        Assert.True((await owner.Post("/api/v1/tasks", new { title = "O'zimga", assigneeUserId = await UserId(owner) })).IsSuccessStatusCode);
        var mine = await J(await owner.Get("/api/v1/notifications"));
        Assert.Equal(0, mine.GetProperty("unread").GetInt32());

        Assert.True((await owner.Post("/api/v1/tasks", new { title = "Mijozga qo'ng'iroq", assigneeUserId = salesId })).IsSuccessStatusCode);
        var n = await J(await sales.Get("/api/v1/notifications"));
        Assert.Equal(1, n.GetProperty("unread").GetInt32());
        var item = n.GetProperty("items")[0];
        Assert.Equal("task_assigned", item.GetProperty("kind").GetString());
        Assert.Equal("Mijozga qo'ng'iroq", item.GetProperty("title").GetString());
        // boshqa a'zo ko'rmaydi
        Assert.Equal(0, (await J(await owner.Get("/api/v1/notifications"))).GetProperty("items").GetArrayLength());

        var id = item.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await sales.Post($"/api/v1/notifications/{id}/read", new { })).StatusCode);
        Assert.Equal(0, (await J(await sales.Get("/api/v1/notifications"))).GetProperty("unread").GetInt32());
        // boshqaning bildirishnomasini o'qildi qilib bo'lmaydi (RLS)
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Post($"/api/v1/notifications/{id}/read", new { })).StatusCode);
    }

    [Fact]
    public async Task Reassigning_a_task_notifies_new_assignee_and_read_all_works()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (sales, salesId) = await AddMember(owner, SystemRoles.Sales);
        var t1 = (await J(await owner.Post("/api/v1/tasks", new { title = "A" }))).GetProperty("id").GetGuid();
        var t2 = (await J(await owner.Post("/api/v1/tasks", new { title = "B" }))).GetProperty("id").GetGuid();
        Assert.True((await owner.Patch($"/api/v1/tasks/{t1}", new { assigneeUserId = salesId })).IsSuccessStatusCode);
        Assert.True((await owner.Patch($"/api/v1/tasks/{t2}", new { assigneeUserId = salesId })).IsSuccessStatusCode);
        Assert.True((await owner.Patch($"/api/v1/tasks/{t2}", new { title = "B2" })).IsSuccessStatusCode); // ijrochi o'zgarmadi — yangi bildirishnoma yo'q
        var n = await J(await sales.Get("/api/v1/notifications"));
        Assert.Equal(2, n.GetProperty("unread").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await sales.Post("/api/v1/notifications/read-all", new { })).StatusCode);
        Assert.Equal(0, (await J(await sales.Get("/api/v1/notifications?unreadOnly=true"))).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Other_tenants_cannot_see_notifications()
    {
        var (o1, _, _) = await IdentityTests.Onboard(f);
        var (o2, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(0, (await J(await o2.Get("/api/v1/notifications"))).GetProperty("unread").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await ApiClient.Create(f)).Get("/api/v1/notifications")).StatusCode);
    }
}
