using System.Net;
using System.Text.Json;
using Crm.Modules.Business;
using Crm.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Crm.IntegrationTests;

public class OwnerTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    static async Task<JsonElement> J(HttpResponseMessage r) => await ApiClient.Json(r);
    static async Task<Guid> UserId(ApiClient c) => (await J(await c.Get("/api/v1/auth/me"))).GetProperty("user").GetProperty("id").GetGuid();

    async Task<(ApiClient C, Guid UserId, string Email)> AddMember(ApiClient owner, Guid roleId)
    {
        var email = IdentityTests.Email();
        Assert.Equal(HttpStatusCode.Accepted, (await owner.Post("/api/v1/orgs/current/invites", new { email, roleId })).StatusCode);
        var c = await ApiClient.Create(f);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/api/v1/auth/accept-invite", new { token = f.Mail.Token(email), name = "M", password = IdentityTests.Pw })).StatusCode);
        return (c, await UserId(c), email);
    }

    static async Task<Guid> Customer(ApiClient c, string name) =>
        (await J(await c.Post("/api/v1/customers", new { name, email = "c@x.uz" }))).GetProperty("id").GetGuid();

    Task<int> SendMail() => f.Services.GetRequiredService<NotificationMailer>().RunOnce();

    [Fact]
    public async Task Reassigning_owner_moves_access_notifies_and_emails_once()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (sales, salesId, email) = await AddMember(owner, SystemRoles.Sales);
        var id = await Customer(owner, "Alfa MChJ");
        Assert.Equal(HttpStatusCode.NotFound, (await sales.Get($"/api/v1/customers/{id}")).StatusCode);
        var before = f.Mail.Count(email);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.Put($"/api/v1/customers/{id}/owner", new { userId = salesId })).StatusCode);
        Assert.Equal(salesId, (await J(await sales.Get($"/api/v1/customers/{id}"))).GetProperty("ownerUserId").GetGuid());
        var n = (await J(await sales.Get("/api/v1/notifications"))).GetProperty("items")[0];
        Assert.Equal("owner_assigned", n.GetProperty("kind").GetString());

        await SendMail();
        await SendMail();
        Assert.Equal(before + 1, f.Mail.Count(email));
        var m = f.Mail.All.Last(x => x.To == email);
        Assert.Contains("Alfa MChJ", m.Subject);
        Assert.Contains($"/customers/{id}", m.Body);

        // "own" ko'lamidagi sotuvchi o'z yozuvini boshqaga o'tkaza olmaydi
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Put($"/api/v1/customers/{id}/owner", new { userId = await UserId(owner) })).StatusCode);
        // begona foydalanuvchi va begona korxona
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Put($"/api/v1/customers/{id}/owner", new { userId = Guid.NewGuid() })).StatusCode);
        var (other, _, _) = await IdentityTests.Onboard(f);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Put($"/api/v1/customers/{id}/owner", new { userId = await UserId(other) })).StatusCode);
    }

    [Fact]
    public async Task Only_members_who_can_edit_are_offered_and_accepted_as_owner()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var ownerId = await UserId(owner);
        var (_, salesId, _) = await AddMember(owner, SystemRoles.Sales);
        var (_, accId, _) = await AddMember(owner, SystemRoles.Accountant);
        var (viewer, viewerId, _) = await AddMember(owner, SystemRoles.Viewer);
        var id = await Customer(owner, "Beta MChJ");

        var list = (await J(await owner.Get("/api/v1/customers/assignees"))).EnumerateArray().Select(x => x.GetProperty("userId").GetGuid()).ToList();
        Assert.Contains(ownerId, list);
        Assert.Contains(salesId, list);
        Assert.DoesNotContain(accId, list);
        Assert.DoesNotContain(viewerId, list);

        var bad = await owner.Put($"/api/v1/customers/{id}/owner", new { userId = viewerId });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("owner_no_access", (await J(bad)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Put($"/api/v1/customers/{id}/owner", new { userId = accId })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Put($"/api/v1/customers/{id}/owner", new { userId = salesId })).StatusCode);
        // ro'yxat faqat yozish huquqi borlarga ochiq
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Get("/api/v1/customers/assignees")).StatusCode);
    }

    [Fact]
    public async Task No_email_when_disabled_or_already_read()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (sales, salesId, email) = await AddMember(owner, SystemRoles.Sales);
        var before = f.Mail.Count(email);

        Assert.True((await owner.Patch("/api/v1/org/settings", new { notificationEmails = false })).IsSuccessStatusCode);
        Assert.True((await owner.Post("/api/v1/tasks", new { title = "A", assigneeUserId = salesId })).IsSuccessStatusCode);
        await SendMail();
        Assert.Equal(before, f.Mail.Count(email));

        Assert.Equal(HttpStatusCode.NoContent, (await sales.Post("/api/v1/notifications/read-all", new { })).StatusCode);
        Assert.True((await owner.Patch("/api/v1/org/settings", new { notificationEmails = true })).IsSuccessStatusCode);
        await SendMail();
        Assert.Equal(before, f.Mail.Count(email));
    }

    [Fact]
    public async Task Manager_without_team_cannot_push_records_to_outsiders()
    {
        var (owner, _, _) = await IdentityTests.Onboard(f);
        var (manager, _, _) = await AddMember(owner, SystemRoles.Manager);
        var (_, salesId, _) = await AddMember(owner, SystemRoles.Sales);
        var id = await Customer(manager, "Beta");
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.Put($"/api/v1/customers/{id}/owner", new { userId = salesId })).StatusCode);
    }
}
