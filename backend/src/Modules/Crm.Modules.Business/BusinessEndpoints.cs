using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Crm.Modules.Business;

public static class BusinessServiceExtensions
{
    public static IServiceCollection AddBusinessModule(this IServiceCollection s)
    {
        s.AddSingleton<ResourceEngine>();
        s.AddSingleton<BusinessStore>();
        s.AddSingleton<PipelineStore>();
        s.AddSingleton<ActivityStore>();
        s.AddSingleton<NotificationStore>();
        s.AddSingleton<ReportStore>();
        s.AddSingleton<CurrencyStore>();
        s.AddHttpClient<IRateSource, CbuRateSource>(c => c.Timeout = TimeSpan.FromSeconds(20));
        s.AddSingleton<CbuRateWorker>();
        s.AddHostedService(sp => sp.GetRequiredService<CbuRateWorker>());
        s.AddSingleton<NotificationMailer>();
        s.AddHostedService(sp => sp.GetRequiredService<NotificationMailer>());
        s.AddSingleton<AiStore>();
        s.AddSingleton<AiCache>();
        s.AddSingleton<StockStore>();
        s.AddHttpClient(AiHttp.Client);
        // Bot tokeni URL yo'lida (api.telegram.org/bot<token>/...): standart HttpClient loglari URL'ni yozadi — o'chiriladi
        s.AddHttpClient(TelegramBot.HttpClientName).RemoveAllLoggers();
        s.AddLeadSources();
        s.AddAutomation();
        s.AddEInvoice();
        s.AddPayments();
        s.AddPlatform();
        s.AddTelephony();
        s.AddSingleton<ImportStore>();
        s.AddSingleton<GeminiAdapter>();
        s.AddSingleton<OpenAiAdapter>();
        s.AddSingleton<ClaudeAdapter>();
        foreach (var t in new[] { typeof(GeminiAdapter), typeof(OpenAiAdapter), typeof(ClaudeAdapter) })
        {
            s.AddSingleton(sp => (IAiAdapter)sp.GetRequiredService(t));
            s.AddSingleton(sp => (IIntegrationTester)sp.GetRequiredService(t));
        }
        s.AddSingleton<IAiProvider, PlatformAiProvider>();
        s.AddSingleton<IAiChat, GeminiChat>();
        s.AddSingleton<IAiChat, OpenAiChat>();
        s.AddSingleton<IAiChat, ClaudeChat>();
        s.AddSingleton<AiAssistant>();
        return s;
    }
}

public static class BusinessEndpoints
{
    public static void MapBusiness(this IEndpointRouteBuilder api)
    {
        foreach (var d in Resources.All) MapResource(api, d);

        // Egalikni o'zgartirish (mijoz, lid, bitim)
        foreach (var d in new[] { Resources.Customers, Resources.Leads, Resources.Deals })
        {
            api.MapGet($"/{d.Route}/assignees", (HttpContext h, ResourceEngine e, IAccessService acl, CancellationToken ct) =>
                e.Assignees(d, h, acl, ct)).RequirePermission(d.Prefix + ".write");
            api.MapPut($"/{d.Route}/{{id:guid}}/owner", (Guid id, OwnerRequest req, HttpContext h, ResourceEngine e, IAccessService acl, CancellationToken ct) =>
                e.ChangeOwner(d, id, req, h, acl, ct)).RequirePermission(d.Prefix + ".write");
        }

        // Lidni mijozga (va xohlansa bitimga) aylantirish; customers.write / deals.write handler ichida tekshiriladi
        api.MapPost("/leads/{id:guid}/convert", (Guid id, ConvertRequest req, HttpContext h, BusinessStore s, CancellationToken ct) => s.ConvertLead(id, req, h, ct)).RequirePermission("leads.write");

        // Bitimlar: bosqich o'zgartirish (tarix bilan), kanban, tarix
        api.MapGet("/deals/kanban", (Guid? pipelineId, HttpContext h, PipelineStore s, CancellationToken ct) => s.Kanban(pipelineId, h, ct)).RequirePermission("deals.read");
        api.MapPatch("/deals/{id:guid}/stage", (Guid id, DealStageRequest req, HttpContext h, PipelineStore s, CancellationToken ct) => s.ChangeStage(id, req, h, ct)).RequirePermission("deals.write");
        api.MapGet("/deals/{id:guid}/history", (Guid id, HttpContext h, BusinessStore s, CancellationToken ct) => s.DealHistory(id, h, ct)).RequirePermission("deals.read");

        // Hisob-faktura: qatorlar bilan yaratish, to'lash, bitta faktura
        api.MapPost("/invoices", (InvoiceRequest req, HttpContext h, BusinessStore s, CancellationToken ct) => s.CreateInvoice(req, h, ct)).RequirePermission("invoices.write");
        api.MapGet("/invoices/{id:guid}/items", (Guid id, HttpContext h, BusinessStore s, CancellationToken ct) => s.InvoiceItems(id, h, ct)).RequirePermission("invoices.read");
        api.MapGet("/stock/policy", (HttpContext h, StockStore s, CancellationToken ct) => s.Policy(h, ct)).RequireMember();
        api.MapPut("/stock/policy", (StockPolicyRequest r, HttpContext h, StockStore s, CancellationToken ct) => s.SetPolicy(r, h, ct)).RequirePermission("org.settings");
        api.MapGet("/products/{id:guid}/stock-movements", (Guid id, HttpContext h, StockStore s, CancellationToken ct) => s.Movements(id, h, ct)).RequirePermission("products.read");
        api.MapPost("/stock/sync", (StockSyncRequest r, HttpContext h, StockStore s, CancellationToken ct) => s.Sync(r, h, ct)).RequirePermission("products.write").RequireFeature("external_stock");
        api.MapPost("/invoices/{id:guid}/pay", (Guid id, HttpContext h, BusinessStore s, CancellationToken ct) => s.PayInvoice(id, h, ct)).RequirePermission("invoices.write");
        api.MapPost("/invoices/{id:guid}/cancel", (Guid id, HttpContext h, BusinessStore s, CancellationToken ct) => s.CancelInvoice(id, h, ct)).RequirePermission("invoices.write");

        // Tasdiqlash: qaror (so'rovchi o'zinikini tasdiqlay olmaydi)
        api.MapPost("/approvals/{id:guid}/decision", (Guid id, DecisionRequest req, HttpContext h, BusinessStore s, CancellationToken ct) => s.Decide(id, req, h, ct)).RequirePermission("approvals.decide");

        // Savdo varonkalari va yo'qotish sabablari (o'qish: deals.read, boshqarish: pipelines.manage)
        api.MapGet("/pipelines", (HttpContext h, PipelineStore s, CancellationToken ct) => s.List(h, ct)).RequirePermission("deals.read");
        api.MapPost("/pipelines", (PipelineCreate r, HttpContext h, PipelineStore s, CancellationToken ct) => s.CreatePipeline(r, h, ct)).RequirePermission("pipelines.manage");
        api.MapPatch("/pipelines/{id:guid}", (Guid id, PipelineUpdate r, HttpContext h, PipelineStore s, CancellationToken ct) => s.UpdatePipeline(id, r, h, ct)).RequirePermission("pipelines.manage");
        api.MapDelete("/pipelines/{id:guid}", (Guid id, HttpContext h, PipelineStore s, CancellationToken ct) => s.ArchivePipeline(id, h, ct)).RequirePermission("pipelines.manage");
        api.MapPost("/pipelines/{id:guid}/stages", (Guid id, StageCreate r, HttpContext h, PipelineStore s, CancellationToken ct) => s.CreateStage(id, r, h, ct)).RequirePermission("pipelines.manage");
        api.MapPut("/pipelines/{id:guid}/stages/order", (Guid id, StageOrder r, HttpContext h, PipelineStore s, CancellationToken ct) => s.ReorderStages(id, r, h, ct)).RequirePermission("pipelines.manage");
        api.MapPatch("/pipelines/{id:guid}/stages/{stageId:guid}", (Guid id, Guid stageId, StageUpdate r, HttpContext h, PipelineStore s, CancellationToken ct) => s.UpdateStage(id, stageId, r, h, ct)).RequirePermission("pipelines.manage");
        api.MapDelete("/pipelines/{id:guid}/stages/{stageId:guid}", (Guid id, Guid stageId, HttpContext h, PipelineStore s, CancellationToken ct) => s.DeleteStage(id, stageId, h, ct)).RequirePermission("pipelines.manage");
        api.MapGet("/loss-reasons", (HttpContext h, PipelineStore s, CancellationToken ct) => s.LossReasons(h, ct)).RequirePermission("deals.read");
        api.MapPost("/loss-reasons", (LossReasonRequest r, HttpContext h, PipelineStore s, CancellationToken ct) => s.CreateLossReason(r, h, ct)).RequirePermission("pipelines.manage");
        api.MapPatch("/loss-reasons/{id:guid}", (Guid id, LossReasonRequest r, HttpContext h, PipelineStore s, CancellationToken ct) => s.UpdateLossReason(id, r, h, ct)).RequirePermission("pipelines.manage");
        api.MapDelete("/loss-reasons/{id:guid}", (Guid id, HttpContext h, PipelineStore s, CancellationToken ct) => s.ArchiveLossReason(id, h, ct)).RequirePermission("pipelines.manage");
        // Tarix va faoliyat lentasi: ruxsat ota yozuv turiga qarab handler ichida tekshiriladi
        api.MapGet("/timeline/{entity}/{id:guid}", (string entity, Guid id, int? limit, HttpContext h, ActivityStore s, CancellationToken ct) => s.Timeline(entity, id, limit, h, ct)).RequireMember();
        api.MapPost("/activities", (ActivityCreate r, HttpContext h, ActivityStore s, CancellationToken ct) => s.Create(r, h, ct)).RequireMember();
        api.MapPatch("/activities/{id:guid}", (Guid id, ActivityUpdate r, HttpContext h, ActivityStore s, CancellationToken ct) => s.Update(id, r, h, ct)).RequireMember();
        api.MapDelete("/activities/{id:guid}", (Guid id, HttpContext h, ActivityStore s, CancellationToken ct) => s.Delete(id, h, ct)).RequireMember();
        api.MapGet("/activities/{id:guid}/versions", (Guid id, HttpContext h, ActivityStore s, CancellationToken ct) => s.Versions(id, h, ct)).RequireMember();
        api.MapGet("/ai/status", (HttpContext h, AiStore s, CancellationToken ct) => s.Status(h, ct)).RequireMember();
        api.MapGet("/ai/deals/{id:guid}/score", (Guid id, HttpContext h, AiStore s, CancellationToken ct) => s.DealScore(id, h, ct)).RequirePermission("deals.read");
        api.MapPost("/ai/deals/{id:guid}/insight", (Guid id, HttpContext h, AiStore s, AiCache c, CancellationToken ct) => s.Insight("deals", id, h, c, ct)).RequirePermission("deals.read").RequireFeature("ai").WithRequestTimeout(TimeSpan.FromSeconds(70));
        api.MapPost("/ai/customers/{id:guid}/insight", (Guid id, HttpContext h, AiStore s, AiCache c, CancellationToken ct) => s.Insight("customers", id, h, c, ct)).RequirePermission("customers.read").RequireFeature("ai").WithRequestTimeout(TimeSpan.FromSeconds(70));
        // AI yordamchi (chat): vositalar foydalanuvchi huquqi bilan; o'zgartirishlar faqat tasdiqdan keyin
        api.MapGet("/ai/assistant", (HttpContext h, AiAssistant s, CancellationToken ct) => s.Status(h, ct)).RequireMember();
        api.MapPut("/ai/assistant/settings", (AiAssistantSettings r, HttpContext h, AiAssistant s, CancellationToken ct) => s.SetSettings(r, h, ct)).RequirePermission("org.settings");
        api.MapGet("/ai/conversations", (HttpContext h, AiAssistant s, CancellationToken ct) => s.Conversations(h, ct)).RequireMember();
        api.MapGet("/ai/conversations/{id:guid}", (Guid id, HttpContext h, AiAssistant s, CancellationToken ct) => s.Conversation(id, h, ct)).RequireMember();
        api.MapDelete("/ai/conversations/{id:guid}", (Guid id, HttpContext h, AiAssistant s, CancellationToken ct) => s.DeleteConversation(id, h, ct)).RequireMember();
        api.MapPost("/ai/chat", (AiChatRequest r, HttpContext h, AiAssistant s, CancellationToken ct) => s.Chat(r, h, ct)).RequireMember().RequireFeature("ai")
            .WithRequestTimeout(TimeSpan.FromSeconds(110)); // bir necha provayder qadami (har biri ≤60 s); mijoz taymauti 120 s
        api.MapPost("/ai/actions/{id:guid}/confirm", (Guid id, HttpContext h, AiAssistant s, CancellationToken ct) => s.Confirm(id, h, ct)).RequireMember().RequireFeature("ai");
        api.MapPost("/ai/actions/{id:guid}/cancel", (Guid id, HttpContext h, AiAssistant s, CancellationToken ct) => s.Cancel(id, h, ct)).RequireMember();
        api.MapGet("/analytics/funnel", (Guid? pipelineId, int? days, HttpContext h, PipelineStore s, CancellationToken ct) => s.Funnel(pipelineId, days, h, ct)).RequirePermission("deals.read");

        // Barcha korxonalardagi menga berilgan vazifalar
        api.MapGet("/notifications", (int? limit, bool? unreadOnly, HttpContext h, NotificationStore s, CancellationToken ct) => s.List(limit, unreadOnly, h, ct)).RequireMember();
        api.MapPost("/notifications/{id:guid}/read", (Guid id, HttpContext h, NotificationStore s, CancellationToken ct) => s.MarkRead(id, h, ct)).RequireMember();
        api.MapPost("/notifications/read-all", (HttpContext h, NotificationStore s, CancellationToken ct) => s.MarkAllRead(h, ct)).RequireMember();
        api.MapGet("/me/tasks", (ClaimsPrincipal u, BusinessStore s, CancellationToken ct) => s.MyTasks(u, ct)).RequireAuthorization();

        // Valyuta kurslari: o'qish hamma a'zoga (summalarni tushunish uchun), yozish korxona sozlamasi huquqi bilan
        api.MapGet("/currencies/rates", (HttpContext h, CurrencyStore s, CancellationToken ct) => s.List(h, ct)).RequireMember();
        api.MapPut("/currencies/rates", (RateRequest r, HttpContext h, CurrencyStore s, CancellationToken ct) => s.Set(r, h, ct)).RequirePermission("org.settings");
        api.MapDelete("/currencies/rates/{currency}/{date}", (string currency, string date, HttpContext h, CurrencyStore s, CancellationToken ct) => s.Delete(currency, date, h, ct)).RequirePermission("org.settings");

        api.MapGet("/analytics/reports", (int? year, HttpContext h, ReportStore s, CancellationToken ct) => s.Yearly(year, h, ct)).RequirePermission("analytics.read");
        api.MapPut("/analytics/targets/{year:int}/{month:int}", (int year, int month, TargetRequest r, HttpContext h, ReportStore s, CancellationToken ct) => s.SetTarget(year, month, r, h, ct)).RequirePermission("org.settings");
        api.MapGet("/analytics/overview", (HttpContext h, ReportStore s, CancellationToken ct) => s.Overview(h, ct)).RequirePermission("analytics.read");
        api.MapGet("/analytics/forecast", (HttpContext h, ReportStore s, CancellationToken ct) => s.Forecast(h, ct)).RequirePermission("analytics.read");
        api.MapGet("/analytics/finance", (HttpContext h, BusinessStore s, CancellationToken ct) => s.FinanceStats(h, ct)).RequirePermission("invoices.read");
        api.MapGet("/analytics/dashboard-summary", (HttpContext h, BusinessStore s, CancellationToken ct) => s.Dashboard(h, ct)).RequireMember(); // har bo'lim o'z o'qish huquqi bilan (Dashboard ichida): maxsus rolda ham panel ochiladi
    }

    private static void MapResource(IEndpointRouteBuilder api, ResourceDef d)
    {
        var g = api.MapGroup("/" + d.Route);
        g.MapGet("", (HttpContext h, ResourceEngine e, CancellationToken ct) => e.List(d, h, ct)).RequirePermission(d.Prefix + ".read");
        g.MapGet("/{id:guid}", (Guid id, HttpContext h, ResourceEngine e, CancellationToken ct) => e.Get(d, id, h, ct)).RequirePermission(d.Prefix + ".read");
        var write = d.WritePermission.Length > 0 ? d.WritePermission : d.Prefix + ".write";
        if (d.AllowCreate) g.MapPost("", (HttpContext h, ResourceEngine e, CancellationToken ct) => e.Create(d, h, ct)).RequirePermission(write);
        g.MapPatch("/{id:guid}", (Guid id, HttpContext h, ResourceEngine e, CancellationToken ct) => e.Update(d, id, h, ct)).RequirePermission(write);
        if (d.AllowDelete) g.MapDelete("/{id:guid}", (Guid id, HttpContext h, ResourceEngine e, CancellationToken ct) => e.Delete(d, id, h, ct)).RequirePermission(d.Prefix + ".delete");
    }
}

public sealed record InvoiceItemRequest(Guid? ProductId, string? Description, decimal Quantity, decimal? UnitPrice);
public sealed record InvoiceRequest(Guid CustomerId, string DueDate, List<InvoiceItemRequest> Items, string? Currency = null, string? VatMode = null);
public sealed record DecisionRequest(string Status);
public sealed record ConvertRequest(string? DealTitle = null, decimal? Value = null, string? Currency = null);
public sealed record OwnerRequest(Guid UserId);
