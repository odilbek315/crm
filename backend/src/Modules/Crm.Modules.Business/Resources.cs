namespace Crm.Modules.Business;

public static class Resources
{
    public static readonly ResourceDef Customers = new()
    {
        Route = "customers",
        Table = "customers",
        PlanLimit = "customers",
        Prefix = "customers",
        Entity = "customer",
        Search = ["name", "email", "company", "phone"],
        Fields =
        [
            new("name", "name", FieldType.Text, Required: true, MaxLength: 200),
            new("email", "email", FieldType.Email, Required: true),
            new("phone", "phone", FieldType.Text, MaxLength: 50),
            new("company", "company", FieldType.Text, MaxLength: 200),
            new("status", "status", FieldType.Text, Allowed: ["Active", "Inactive", "Lead", "Churned"], Filter: true),
            new("value", "value", FieldType.Decimal, Min: 0, Max: 100_000_000_000_000m),
            new("currency", "currency", FieldType.Currency),
            // E-faktura rekvizitlari
            new("tin", "tin", FieldType.Text, MaxLength: 9, Digits: 9),
            new("pinfl", "pinfl", FieldType.Text, MaxLength: 14, Digits: 14),
            new("legalName", "legal_name", FieldType.Text, MaxLength: 300),
            new("legalAddress", "legal_address", FieldType.Text, MaxLength: 500),
            new("bankAccount", "bank_account", FieldType.Text, MaxLength: 20, Digits: 20),
            new("bankMfo", "bank_mfo", FieldType.Text, MaxLength: 5, Digits: 5),
            new("vatRegCode", "vat_reg_code", FieldType.Text, MaxLength: 12, Digits: 12),
        ],
    };

    public static readonly ResourceDef Leads = new()
    {
        Route = "leads",
        Table = "leads",
        Prefix = "leads",
        Entity = "lead",
        Search = ["name", "email", "company", "phone"],
        Fields =
        [
            new("name", "name", FieldType.Text, Required: true, MaxLength: 200),
            new("email", "email", FieldType.Email),                 // email yoki telefon (bazadagi trigger tekshiradi)
            new("phone", "phone", FieldType.Text, MaxLength: 30),
            new("company", "company", FieldType.Text, MaxLength: 200),
            new("source", "source", FieldType.Text, MaxLength: 100, Filter: true),
            new("status", "status", FieldType.Text, Allowed: ["New", "Contacted", "Qualified", "Proposal Sent", "Negotiation", "Won", "Lost", "Unqualified", "Converted"], Filter: true),
            new("score", "score", FieldType.Int, Min: 0, Max: 100),
            new("utmSource", "utm_source", FieldType.Text, MaxLength: 200, Filter: true, Update: false),
            new("utmMedium", "utm_medium", FieldType.Text, MaxLength: 200, Update: false),
            new("utmCampaign", "utm_campaign", FieldType.Text, MaxLength: 200, Filter: true, Update: false),
            new("utmTerm", "utm_term", FieldType.Text, MaxLength: 200, Update: false),
            new("utmContent", "utm_content", FieldType.Text, MaxLength: 200, Update: false),
            new("referrer", "referrer", FieldType.Text, MaxLength: 1000, Update: false),
            new("landingPage", "landing_page", FieldType.Text, MaxLength: 1000, Update: false),
            new("externalRef", "external_ref", FieldType.Text, Create: false, Update: false),
            new("convertedCustomerId", "converted_customer_id", FieldType.Guid, Create: false, Update: false),
            new("convertedDealId", "converted_deal_id", FieldType.Guid, Create: false, Update: false),
        ],
    };

    public static readonly ResourceDef Deals = new()
    {
        Route = "deals",
        Table = "deals",
        Prefix = "deals",
        Entity = "deal",
        Search = ["title"],
        ExtraJoin = "left join customers c on c.id = t.customer_id and c.org_id = t.org_id",
        ExtraSelect = "c.name as \"customerName\", t.stage as \"stage\", t.outcome as \"outcome\", t.lost_reason_id as \"lostReasonId\", t.lost_note as \"lostNote\", t.closed_at as \"closedAt\"",
        Fields =
        [
            new("title", "title", FieldType.Text, Required: true, MaxLength: 200),
            new("value", "value", FieldType.Decimal, Min: 0, Max: 100_000_000_000_000m),
            new("currency", "currency", FieldType.Currency),
            // Bosqich/varonka yaratishda beriladi (bo'lmasa standart varonkaning birinchi bosqichi); keyin faqat /stage orqali (tarix yoziladi)
            new("pipelineId", "pipeline_id", FieldType.Guid, Update: false, Filter: true),
            new("stageId", "stage_id", FieldType.Guid, Update: false, Filter: true),
            new("expectedClose", "expected_close", FieldType.Date),
            new("customerId", "customer_id", FieldType.Guid, Filter: true, CustomerRef: true),
        ],
    };

    public static readonly ResourceDef Tasks = new()
    {
        Route = "tasks",
        Table = "tasks",
        Prefix = "tasks",
        Entity = "task",
        Search = ["title", "description"],
        ExtraOwn = "t.assignee_user_id = @sc_user", // ijrochi o'z vazifasini ko'radi
        Fields =
        [
            new("title", "title", FieldType.Text, Required: true, MaxLength: 300),
            new("description", "description", FieldType.Text, MaxLength: 5000),
            new("status", "status", FieldType.Text, Allowed: ["TODO", "IN_PROGRESS", "REVIEW", "DONE"], Filter: true),
            new("priority", "priority", FieldType.Text, Allowed: ["LOW", "MEDIUM", "HIGH"], Filter: true),
            new("dueDate", "due_date", FieldType.Timestamp),
            new("assigneeUserId", "assignee_user_id", FieldType.Guid, Filter: true, MemberRef: true),
            new("customerId", "customer_id", FieldType.Guid, Filter: true, CustomerRef: true),
            new("dealId", "deal_id", FieldType.Guid, Filter: true, DealRef: true),
        ],
    };

    public static readonly ResourceDef Products = new()
    {
        Route = "products",
        Table = "products",
        Prefix = "products",
        Entity = "product",
        Search = ["name", "sku", "brand"],
        Fields =
        [
            new("name", "name", FieldType.Text, Required: true, MaxLength: 200),
            new("sku", "sku", FieldType.Text, Required: true, MaxLength: 100),
            new("category", "category", FieldType.Text, Required: true, MaxLength: 100, Filter: true),
            new("price", "price", FieldType.Decimal, Min: 0, Max: 100_000_000_000_000m),
            new("cost", "cost", FieldType.Decimal, Min: 0, Max: 100_000_000_000_000m),
            new("currency", "currency", FieldType.Currency),
            new("stock", "stock", FieldType.Decimal, Min: 0, Max: 1_000_000_000),
            new("kind", "kind", FieldType.Text, Allowed: ["goods", "service"], Filter: true), // service — qoldiqsiz
            new("status", "status", FieldType.Text, Allowed: ["In Stock", "Low Stock", "Out of Stock"], Filter: true),
            new("brand", "brand", FieldType.Text, MaxLength: 100),
            new("mxikCode", "mxik_code", FieldType.Text, MaxLength: 17, Digits: 17),   // MXIK (IKPU)
            new("packageCode", "package_code", FieldType.Text, MaxLength: 20, Digits: -20), // 1–20 raqam
            new("unitName", "unit_name", FieldType.Text, MaxLength: 50),
        ],
    };

    public static readonly ResourceDef Employees = new()
    {
        Route = "employees",
        Table = "employees",
        Prefix = "employees",
        Entity = "employee",
        Search = ["name", "email", "department"],
        Fields =
        [
            new("name", "name", FieldType.Text, Required: true, MaxLength: 200),
            new("email", "email", FieldType.Email, Required: true),
            new("department", "department", FieldType.Text, MaxLength: 100, Filter: true),
            new("role", "role", FieldType.Text, MaxLength: 100),
            new("status", "status", FieldType.Text, Allowed: ["Active", "On Leave", "Terminated"], Filter: true),
        ],
    };

    public static readonly ResourceDef Documents = new()
    {
        Route = "documents",
        Table = "documents",
        Prefix = "documents",
        Entity = "document",
        Search = ["title"],
        // Fayl bilan o'chirish DocumentFiles.Delete'da (saqlashdagi faylni ham o'chiradi)
        AllowDelete = false,
        ExtraJoin = "left join users du on du.id = t.owner_user_id",
        ExtraSelect = "du.name as \"uploaderName\", (t.storage_key is not null) as \"hasFile\"",
        Fields =
        [
            new("title", "title", FieldType.Text, Required: true, MaxLength: 300),
            new("type", "type", FieldType.Text, MaxLength: 30, Filter: true),
            // Hajm fayl yuklanganda serverda yoziladi; qo'lda o'zgartirib bo'lmaydi (kvotani aylanib o'tmaslik uchun)
            new("size", "size", FieldType.Int, Min: 0, Max: int.MaxValue, Update: false),
            new("fileName", "file_name", FieldType.Text, MaxLength: 255, Create: false, Update: false),
            new("contentType", "content_type", FieldType.Text, MaxLength: 100, Create: false, Update: false),
            new("url", "url", FieldType.Text, MaxLength: 2000, HttpUrl: true), // faqat http/https: javascript: kabi sxemalar XSS beradi
            new("status", "status", FieldType.Text, Allowed: ["Active", "Archived"], Filter: true),
            new("customerId", "customer_id", FieldType.Guid, Filter: true, CustomerRef: true),
            new("dealId", "deal_id", FieldType.Guid, Filter: true, DealRef: true),
        ],
    };

    public static readonly ResourceDef Approvals = new()
    {
        Route = "approvals",
        Table = "approvals",
        Prefix = "approvals",
        Entity = "approval",
        WritePermission = "approvals.write",
        Search = ["title"],
        // So'rovchining shu korxonadagi roli (a'zolik org_id bilan cheklanadi: RLS boshqa korxonadagi o'z a'zoligini ham ko'rsatadi)
        ExtraJoin = "left join users ru on ru.id = t.owner_user_id left join memberships rm on rm.user_id = t.owner_user_id and rm.org_id = t.org_id left join roles rr on rr.id = rm.role_id",
        ExtraSelect = "ru.name as \"requesterName\", ru.email as \"requesterEmail\", rr.name as \"requesterRole\", rr.key as \"requesterRoleKey\"",
        AllowDelete = false,
        Fields =
        [
            new("title", "title", FieldType.Text, Required: true, MaxLength: 300, Update: false),
            new("type", "type", FieldType.Text, MaxLength: 50, Update: false, Filter: true),
            new("amount", "amount", FieldType.Decimal, Min: 0, Max: 100_000_000_000_000m, Update: false),
            new("currency", "currency", FieldType.Currency, Update: false),
            new("status", "status", FieldType.Text, Create: false, Update: false, Filter: true),   // faqat /decision orqali o'zgaradi
            new("decidedBy", "decided_by", FieldType.Guid, Create: false, Update: false),
            new("decidedAt", "decided_at", FieldType.Timestamp, Create: false, Update: false),
        ],
    };

    // Hisob-faktura: yaratish maxsus endpoint orqali (qatorlar bilan, summa serverda hisoblanadi)
    public static readonly ResourceDef Invoices = new()
    {
        Route = "invoices",
        Table = "invoices",
        Prefix = "invoices",
        Entity = "invoice",
        AllowCreate = false,
        ExtraJoin = "left join customers c on c.id = t.customer_id and c.org_id = t.org_id",
        ExtraSelect = "c.name as \"customerName\"",
        DeleteGuardSql = "t.status <> 'Paid'",
        DeleteGuardMessage = "To'langan hisob-fakturani o'chirib bo'lmaydi",
        Search = [],
        Fields =
        [
            new("customerId", "customer_id", FieldType.Guid, Create: false, Update: false, Filter: true),
            new("amount", "amount", FieldType.Decimal, Create: false, Update: false),
            new("currency", "currency", FieldType.Currency, Create: false, Update: false),
            new("dueDate", "due_date", FieldType.Date),
            new("status", "status", FieldType.Text, Create: false, Update: false, Filter: true),
            new("paidAt", "paid_at", FieldType.Timestamp, Create: false, Update: false),
            // QQS yaratishda serverda hisoblanadi (hujjat nusxasi)
            new("vatMode", "vat_mode", FieldType.Text, Create: false, Update: false),
            new("vatRate", "vat_rate", FieldType.Decimal, Create: false, Update: false),
            new("vatAmount", "vat_amount", FieldType.Decimal, Create: false, Update: false),
        ],
    };

    public static readonly ResourceDef[] All = [Customers, Leads, Deals, Tasks, Products, Employees, Documents, Approvals, Invoices];
}
