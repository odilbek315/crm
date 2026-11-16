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
        return s;
    }
}

public static class BusinessEndpoints
{
    public static void MapBusiness(this IEndpointRouteBuilder api)
    {
        foreach (var d in Resources.All) MapResource(api, d);

        // Bitimlar: bosqich o'zgartirish (tarix bilan), kanban, tarix
        api.MapGet("/deals/kanban", (HttpContext h, BusinessStore s, CancellationToken ct) => s.Kanban(h, ct)).RequirePermission("deals.read");
        api.MapPatch("/deals/{id:guid}/stage", (Guid id, StageRequest req, HttpContext h, BusinessStore s, CancellationToken ct) => s.ChangeStage(id, req, h, ct)).RequirePermission("deals.write");
        api.MapGet("/deals/{id:guid}/history", (Guid id, HttpContext h, BusinessStore s, CancellationToken ct) => s.DealHistory(id, h, ct)).RequirePermission("deals.read");

        // Hisob-faktura: qatorlar bilan yaratish, to'lash, bitta faktura
        api.MapPost("/invoices", (InvoiceRequest req, HttpContext h, BusinessStore s, CancellationToken ct) => s.CreateInvoice(req, h, ct)).RequirePermission("invoices.write");
        api.MapGet("/invoices/{id:guid}/items", (Guid id, HttpContext h, BusinessStore s, CancellationToken ct) => s.InvoiceItems(id, h, ct)).RequirePermission("invoices.read");
        api.MapPost("/invoices/{id:guid}/pay", (Guid id, HttpContext h, BusinessStore s, CancellationToken ct) => s.PayInvoice(id, h, ct)).RequirePermission("invoices.write");

        // Tasdiqlash: qaror (so'rovchi o'zinikini tasdiqlay olmaydi)
        api.MapPost("/approvals/{id:guid}/decision", (Guid id, DecisionRequest req, HttpContext h, BusinessStore s, CancellationToken ct) => s.Decide(id, req, h, ct)).RequirePermission("approvals.decide");

        // Barcha korxonalardagi menga berilgan vazifalar
        api.MapGet("/me/tasks", (ClaimsPrincipal u, BusinessStore s, CancellationToken ct) => s.MyTasks(u, ct)).RequireAuthorization();

        api.MapGet("/analytics/finance", (HttpContext h, BusinessStore s, CancellationToken ct) => s.FinanceStats(h, ct)).RequirePermission("invoices.read");
        api.MapGet("/analytics/dashboard-summary", (HttpContext h, BusinessStore s, CancellationToken ct) => s.Dashboard(h, ct)).RequirePermission("analytics.read");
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

public sealed record StageRequest(string Stage, string? Notes);
public sealed record InvoiceItemRequest(Guid? ProductId, string? Description, decimal Quantity, decimal? UnitPrice);
public sealed record InvoiceRequest(Guid CustomerId, string DueDate, List<InvoiceItemRequest> Items);
public sealed record DecisionRequest(string Status);
