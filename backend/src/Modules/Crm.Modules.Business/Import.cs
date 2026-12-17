using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>Jadval faylini (CSV yoki XLSX) satrlar ro'yxatiga o'giradi. Tashqi kutubxonasiz: XLSX — zip ichidagi XML.</summary>
public static class SheetReader
{
    public const int MaxRows = 5000;
    public const long MaxBytes = 5 * 1024 * 1024;

    public static List<string[]> Read(Stream s, string fileName)
    {
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var bytes = ms.ToArray();
        var isZip = bytes.Length > 4 && bytes[0] == 'P' && bytes[1] == 'K';
        if (fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || isZip) return Xlsx(bytes);
        if (fileName.EndsWith(".xls", StringComparison.OrdinalIgnoreCase)) throw new FormatException("Eski .xls formati qo'llanmaydi — faylni .xlsx yoki .csv qilib saqlang");
        return Csv(Decode(bytes));
    }

    /// <summary>UTF-8 (BOM bilan yoki BOMsiz); UTF-8 bo'lmasa — Windows-1251 (rus Excel'i CSV'ni shunday saqlaydi).</summary>
    private static string Decode(byte[] b)
    {
        try { return new UTF8Encoding(false, true).GetString(b).TrimStart('﻿'); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1251).GetString(b);
        }
    }

    public static List<string[]> Csv(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        var delim = new[] { ';', ',', '\t' }.OrderByDescending(d => firstLine.Count(ch => ch == d)).First();
        var rows = new List<string[]>();
        var row = new List<string>(); var cell = new StringBuilder(); var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
                else cell.Append(ch);
                continue;
            }
            if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch == delim) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                if (row.Any(x => x.Length > 0)) rows.Add([.. row]);
                row.Clear();
                if (rows.Count > MaxRows + 1) throw new FormatException($"Satrlar juda ko'p (ko'pi bilan {MaxRows})");
            }
            else cell.Append(ch);
        }
        row.Add(cell.ToString());
        if (row.Any(x => x.Length > 0)) rows.Add([.. row]);
        return rows;
    }

    private static readonly XmlReaderSettings Safe = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = false };

    private static List<string[]> Xlsx(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Stream Open(ZipArchiveEntry e)
        {
            if (e.Length > 50 * 1024 * 1024) throw new FormatException("Fayl ichidagi jadval juda katta");
            return e.Open();
        }
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
        {
            using var r = XmlReader.Create(Open(ss), Safe);
            StringBuilder? cur = null;
            while (r.Read())
            {
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "si") cur = new StringBuilder();
                else if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && cur is not null) cur.Append(r.ReadElementContentAsString());
                if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "si" && cur is not null) { shared.Add(cur.ToString()); cur = null; }
                if (shared.Count > 1_000_000) throw new FormatException("Fayl juda katta");
            }
        }
        var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")
            ?? zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).OrderBy(e => e.FullName).FirstOrDefault()
            ?? throw new FormatException("Excel faylida varaq topilmadi");
        var rows = new List<string[]>();
        using (var r = XmlReader.Create(Open(sheet), Safe))
        {
            Dictionary<int, string>? row = null; int col = 0; string? type = null;
            while (r.Read())
            {
                if (r.NodeType == XmlNodeType.Element)
                {
                    switch (r.LocalName)
                    {
                        case "row": row = []; col = 0; break;
                        case "c":
                            type = r.GetAttribute("t");
                            col = r.GetAttribute("r") is { } a ? ColIndex(a) : col + 1;
                            break;
                        case "v" when row is not null:
                            {
                                var v = r.ReadElementContentAsString();
                                row[col] = type switch
                                {
                                    "s" => int.TryParse(v, out var si) && si >= 0 && si < shared.Count ? shared[si] : "",
                                    "b" => v == "1" ? "TRUE" : "FALSE",
                                    _ => Number(v),
                                };
                                break;
                            }
                        case "t" when row is not null && type == "inlineStr":
                            row[col] = (row.GetValueOrDefault(col) ?? "") + r.ReadElementContentAsString();
                            break;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "row" && row is not null)
                {
                    if (row.Count > 0 && row.Values.Any(x => x.Length > 0))
                    {
                        var arr = new string[Math.Min(row.Keys.Max() + 1, 200)];
                        for (var i = 0; i < arr.Length; i++) arr[i] = row.GetValueOrDefault(i) ?? "";
                        rows.Add(arr);
                    }
                    row = null;
                    if (rows.Count > MaxRows + 1) throw new FormatException($"Satrlar juda ko'p (ko'pi bilan {MaxRows})");
                }
            }
        }
        return rows;
    }

    /// <summary>"998901234567" yoki "9.98901234567E+11" — telefon raqami ilmiy ko'rinishda buzilmasin.</summary>
    private static string Number(string v) =>
        v.Contains('E', StringComparison.OrdinalIgnoreCase) && decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d.ToString("0.##########", CultureInfo.InvariantCulture) : v;

    private static int ColIndex(string cellRef)
    {
        var n = 0;
        foreach (var ch in cellRef) { if (ch is >= 'A' and <= 'Z') n = n * 26 + (ch - 'A' + 1); else break; }
        return Math.Max(0, n - 1);
    }
}

/// <summary>
/// Mijoz/lidlarni fayldan import: avval sinov (dryRun) — nima yaratiladi/yangilanadi/o'tkaziladi va xatolar; keyin haqiqiy import
/// bitta tranzaksiyada (har satr o'z saqlash nuqtasi bilan: bitta satr xatosi qolganlarini buzmaydi).
/// Dublikat: email yoki telefon (oxirgi 9 raqam) bo'yicha — korxona bo'yicha va fayl ichida.
/// </summary>
public sealed partial class ImportStore(NpgsqlDataSource ds, IPlanService plans)
{
    public static readonly Dictionary<string, string[]> Fields = new()
    {
        ["customers"] = ["name", "email", "phone", "company", "status", "value"],
        ["leads"] = ["name", "email", "phone", "company", "source", "status", "score"],
    };
    private static readonly Dictionary<string, string[]> Synonyms = new()
    {
        ["name"] = ["name", "full name", "fullname", "ism", "ismi", "fio", "f.i.o", "f.i.sh", "fish", "имя", "фио", "mijoz", "клиент", "контакт", "contact"],
        ["email"] = ["email", "e-mail", "mail", "pochta", "почта", "эл. почта", "электронная почта"],
        ["phone"] = ["phone", "telefon", "телефон", "tel", "тел", "mobile", "raqam", "номер", "telefon raqami"],
        ["company"] = ["company", "kompaniya", "компания", "tashkilot", "организация", "firma", "фирма", "korxona"],
        ["source"] = ["source", "manba", "источник", "kanal", "канал"],
        ["status"] = ["status", "holat", "статус"],
        ["value"] = ["value", "summa", "сумма", "qiymat"],
        ["score"] = ["score", "ball", "балл", "reyting"],
    };
    private static readonly string[] CustomerStatus = ["Active", "Inactive", "Lead", "Churned"];
    private static readonly string[] LeadStatus = ["New", "Contacted", "Qualified", "Proposal Sent", "Negotiation", "Won", "Lost", "Unqualified"];
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex EmailRx();

    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);

    public static Dictionary<string, int> Suggest(string[] headers, string entity)
    {
        var map = new Dictionary<string, int>();
        foreach (var f in Fields[entity])
        {
            var i = Array.FindIndex(headers, h => Synonyms[f].Contains(h.Trim().ToLowerInvariant().TrimEnd(':', '*')));
            if (i >= 0 && !map.ContainsValue(i)) map[f] = i;
        }
        return map;
    }

    private sealed record Row(int Line, string? Name, string? Email, string? Phone, string? Company, string? Status, string? Source, decimal? Value, int? Score);

    public async Task<IResult> Run(string entity, HttpContext h, CancellationToken ct)
    {
        if (!Fields.ContainsKey(entity)) return Problem(404, "Bunday import yo'q");
        var a = h.Access();
        if (!a.Can($"{entity}.write")) return Problem(403, "Ruxsat yo'q");
        if (await plans.RequireFeature(a.OrgId, "import", ct) is { } block) return block.ToResult();
        if (!h.Request.HasFormContentType) return Problem(400, "Fayl yuborilmadi");
        var form = await h.Request.ReadFormAsync(ct);
        if (form.Files.GetFile("file") is not { } file) return Problem(400, "Fayl yuborilmadi");
        if (file.Length > SheetReader.MaxBytes) return Problem(400, "Fayl 5 MB dan katta");
        var dryRun = form["dryRun"].ToString() != "false";
        var mode = form["duplicates"].ToString() is { Length: > 0 } m ? m : "skip";
        if (mode is not ("skip" or "update" or "create")) return Problem(400, "Dublikat rejimi: skip | update | create");
        var defaultSource = form["defaultSource"].ToString() is { Length: > 0 and <= 100 } ds0 ? ds0.Trim() : null;

        List<string[]> rows;
        try { await using var st = file.OpenReadStream(); rows = SheetReader.Read(st, file.FileName); }
        catch (Exception e) when (e is FormatException or InvalidDataException or XmlException) { return Problem(400, e.Message.Length < 200 ? e.Message : "Fayl o'qilmadi", "bad_file"); }
        if (rows.Count < 2) return Problem(400, "Faylda sarlavha va kamida bitta satr bo'lishi kerak", "empty");
        var headers = rows[0].Select(x => x.Trim()).ToArray();
        var data = rows.Skip(1).ToList();

        Dictionary<string, int> map;
        if (form["mapping"].ToString() is { Length: > 0 } mj)
        {
            try { map = JsonSerializer.Deserialize<Dictionary<string, int>>(mj) ?? []; }
            catch (JsonException) { return Problem(400, "Moslash (mapping) noto'g'ri"); }
            if (map.Any(kv => !Fields[entity].Contains(kv.Key) || kv.Value < 0 || kv.Value >= headers.Length)) return Problem(400, "Moslash (mapping) noto'g'ri");
        }
        else map = Suggest(headers, entity);
        if (!map.ContainsKey("name")) return Problem(400, "\"Ism\" ustunini tanlang", "mapping_required");
        if (entity == "customers" && !map.ContainsKey("email")) return Problem(400, "Mijoz uchun \"Email\" ustuni majburiy", "mapping_required");
        if (entity == "leads" && !map.ContainsKey("email") && !map.ContainsKey("phone")) return Problem(400, "\"Email\" yoki \"Telefon\" ustunini tanlang", "mapping_required");

        // 1) Satrlarni tekshirish
        var errors = new List<object>();
        var parsed = new List<Row>();
        for (var i = 0; i < data.Count; i++)
        {
            var r = data[i]; var line = i + 2;
            string? Get(string f, int max)
            {
                if (!map.TryGetValue(f, out var ix) || ix >= r.Length) return null;
                var v = r[ix].Trim();
                return v.Length == 0 ? null : v.Length > max ? v[..max] : v;
            }
            var email = Get("email", 254)?.ToLowerInvariant();
            var phone = Get("phone", 30);
            var name = Get("name", 200) ?? email ?? phone;
            string? err = null;
            if (name is null) err = "Ism bo'sh";
            else if (email is not null && !EmailRx().IsMatch(email)) err = $"Email noto'g'ri: {email}";
            else if (entity == "customers" && email is null) err = "Email bo'sh";
            else if (entity == "leads" && email is null && phone is null) err = "Email yoki telefon kerak";
            else if (phone is not null && phone.Count(char.IsAsciiDigit) < 5) err = $"Telefon noto'g'ri: {phone}";
            var status = Get("status", 50);
            var allowed = entity == "customers" ? CustomerStatus : LeadStatus;
            if (err is null && status is not null)
            {
                var hit = allowed.FirstOrDefault(s => s.Equals(status, StringComparison.OrdinalIgnoreCase));
                if (hit is null) err = $"Holat noto'g'ri: {status} ({string.Join(", ", allowed)})"; else status = hit;
            }
            decimal? value = null; int? score = null;
            if (err is null && Get("value", 40) is { } vs)
            {
                if (decimal.TryParse(vs.Replace(" ", "").Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var dv) && dv is >= 0 and < 100_000_000_000_000m) value = dv;
                else err = $"Summa noto'g'ri: {vs}";
            }
            if (err is null && Get("score", 10) is { } sc)
            {
                if (int.TryParse(sc, out var si) && si is >= 0 and <= 100) score = si; else err = $"Ball 0–100 bo'lsin: {sc}";
            }
            if (err is not null) { if (errors.Count < 200) errors.Add(new { row = line, message = err }); continue; }
            parsed.Add(new Row(line, name, email, phone, Get("company", 200), status, entity == "leads" ? Get("source", 100) ?? defaultSource : null, value, score));
        }

        // 2) Dublikatlar va yozish
        var g = a.Grant($"{entity}.write");
        int created = 0, updated = 0, skipped = 0;
        var seenEmail = new HashSet<string>(); var seenPhone = new HashSet<string>();
        var (c, tx) = await OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);
        await using var _ = c; await using var __ = tx;
        foreach (var r in parsed)
        {
            string? pk = null;
            if (r.Phone is not null) { var dg = new string(r.Phone.Where(char.IsAsciiDigit).ToArray()); pk = dg.Length > 9 ? dg[^9..] : dg; }
            var inFile = (r.Email is not null && !seenEmail.Add(r.Email)) | (pk is not null && !seenPhone.Add(pk));
            Guid? dupId = null; Guid? dupOwner = null; Guid? dupTeam = null;
            await using (var q = new NpgsqlCommand($"""
                select id, owner_user_id, team_id from {entity} where deleted_at is null
                   and ((@e::text is not null and email = @e::citext) or (@pk::text is not null and phone_key(phone) = @pk)) limit 1
                """, c, tx))
            {
                q.Parameters.AddWithValue("e", NpgsqlTypes.NpgsqlDbType.Text, (object?)r.Email ?? DBNull.Value);
                q.Parameters.AddWithValue("pk", NpgsqlTypes.NpgsqlDbType.Text, (object?)pk ?? DBNull.Value);
                await using var rd = await q.ExecuteReaderAsync(ct);
                if (await rd.ReadAsync(ct)) { dupId = rd.GetGuid(0); dupOwner = rd.IsDBNull(1) ? null : rd.GetGuid(1); dupTeam = rd.IsDBNull(2) ? null : rd.GetGuid(2); }
            }
            var isDup = dupId is not null || inFile;
            // Mijozda email noyob: "create" rejimida ham email dublikati yaratilmaydi
            var mustSkip = isDup && (mode == "skip" || (mode == "create" && entity == "customers" && r.Email is not null && (dupId is not null || inFile)));
            if (mustSkip) { skipped++; continue; }
            if (isDup && mode == "update")
            {
                if (dupId is null) { skipped++; continue; } // faqat fayl ichida takror (sinov rejimi) — birinchisi yetarli
                var can = g.Scope == Scope.Org || dupOwner == a.UserId || (g.Scope == Scope.Team && dupTeam is { } t && g.TeamIds.Contains(t));
                if (!can) { skipped++; if (errors.Count < 200) errors.Add(new { row = r.Line, message = "Dublikat boshqa xodimga tegishli — yangilanmadi" }); continue; }
                if (!dryRun)
                {
                    await tx.SaveAsync("r", ct);
                    try
                    {
                        await using var u = new NpgsqlCommand($"""
                            update {entity} set name = coalesce(@n, name), email = coalesce(@e::citext, email), phone = coalesce(@p, phone), company = coalesce(@co, company),
                                   status = coalesce(@st, status){(entity == "customers" ? ", value = coalesce(@v, value)" : ", source = coalesce(@src, source), score = coalesce(@sc, score)")},
                                   row_version = row_version + 1, updated_at = now()
                             where id = @id
                            """, c, tx);
                        Bind(u, r); u.Parameters.AddWithValue("id", dupId.Value);
                        await u.ExecuteNonQueryAsync(ct);
                        await tx.ReleaseAsync("r", ct);
                    }
                    catch (PostgresException e)
                    {
                        await tx.RollbackAsync("r", ct);
                        if (errors.Count < 200) errors.Add(new { row = r.Line, message = e.MessageText }); continue;
                    }
                }
                updated++; continue;
            }
            if (!dryRun)
            {
                await tx.SaveAsync("r", ct);
                try
                {
                    var cols = entity == "customers" ? "name, email, phone, company, status, value" : "name, email, phone, company, status, source, score";
                    var vals = entity == "customers" ? "@n, @e::citext, @p, @co, coalesce(@st, 'Active'), coalesce(@v, 0)" : "@n, @e::citext, @p, @co, coalesce(@st, 'New'), @src, coalesce(@sc, 0)";
                    await using var ins = new NpgsqlCommand($"insert into {entity}(org_id, owner_user_id, team_id, {cols}) values (@o, @me, @team, {vals})", c, tx);
                    Bind(ins, r);
                    ins.Parameters.AddWithValue("o", a.OrgId); ins.Parameters.AddWithValue("me", a.UserId);
                    ins.Parameters.AddWithValue("team", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)a.TeamId ?? DBNull.Value);
                    await ins.ExecuteNonQueryAsync(ct);
                    await tx.ReleaseAsync("r", ct);
                }
                catch (PostgresException e)
                {
                    await tx.RollbackAsync("r", ct);
                    if (errors.Count < 200) errors.Add(new { row = r.Line, message = e.MessageText }); continue;
                }
            }
            created++;
        }

        if (entity == "customers" && created > 0 && await plans.CheckLimit(a.OrgId, "customers", created, ct: ct) is { } limit)
            return limit.ToResult(); // tranzaksiya yopilmaydi — hech narsa yozilmaydi

        var result = new
        {
            dryRun,
            total = data.Count,
            created,
            updated,
            skipped,
            failed = data.Count - created - updated - skipped,
            errors,
            headers,
            mapping = map,
            sample = data.Take(5),
        };
        if (!dryRun)
        {
            await AuditLog.Append(c, tx, "import.completed", entity, file.FileName.Length > 200 ? file.FileName[..200] : file.FileName,
                new { created, updated, skipped, failed = result.failed, mode }, h.Connection.RemoteIpAddress?.ToString(), ct);
            await tx.CommitAsync(ct);
        }
        return Results.Ok(result);
    }

    private static void Bind(NpgsqlCommand q, Row r)
    {
        void P(string n, object? v, NpgsqlTypes.NpgsqlDbType t) => q.Parameters.AddWithValue(n, t, v ?? DBNull.Value);
        P("n", r.Name, NpgsqlTypes.NpgsqlDbType.Text); P("e", r.Email, NpgsqlTypes.NpgsqlDbType.Text); P("p", r.Phone, NpgsqlTypes.NpgsqlDbType.Text);
        P("co", r.Company, NpgsqlTypes.NpgsqlDbType.Text); P("st", r.Status, NpgsqlTypes.NpgsqlDbType.Text); P("src", r.Source, NpgsqlTypes.NpgsqlDbType.Text);
        P("v", r.Value, NpgsqlTypes.NpgsqlDbType.Numeric); P("sc", r.Score, NpgsqlTypes.NpgsqlDbType.Integer);
    }
}

public static class ImportEndpoints
{
    public static void MapImport(this IEndpointRouteBuilder api) =>
        api.MapPost("/import/{entity}", (string entity, HttpContext h, ImportStore s, CancellationToken ct) => s.Run(entity, h, ct))
            .RequireMember().DisableAntiforgery().Accepts<IFormFile>("multipart/form-data");
}
