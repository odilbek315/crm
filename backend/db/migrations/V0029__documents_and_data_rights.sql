-- Hujjat fayllari, korxona ma'lumotlari eksporti, korxonani o'chirish (kutish muddati bilan), audit saqlash muddati,
-- foydalanuvchining o'z hisobini o'chirishi.
-- Fayllarning o'zi bazada emas, IFileStorage'da (lokal disk yoki S3): bazada faqat korxonaga bog'langan tasodifiy kalit.
-- Korxonalararo ishlaydigan amallar (navbat, tozalash) — security definer funksiyalar, faqat crm_app chaqira oladi.
-- O'chirish va qisqartirish funksiyalari session_replication_role = replica bilan ishlaydi: audit_log'ning
-- "faqat qo'shish" triggeri va FK tekshiruvlari faqat shu funksiyalar ichida o'chadi, ilova roli uchun o'zgarmaydi.

-- ---------- hujjat fayllari ----------
alter table documents
  add column storage_key text check (storage_key is null or storage_key ~ '^orgs/[0-9a-f]{32}/docs/[0-9a-f]{32}$'),
  add column content_type text check (content_type is null or length(content_type) <= 100),
  add column file_name text check (file_name is null or length(file_name) between 1 and 255),
  add column sha256 text check (sha256 is null or sha256 ~ '^[0-9a-f]{64}$');
create unique index documents_storage_key on documents(storage_key) where storage_key is not null;
create index documents_storage_usage on documents(org_id) where storage_key is not null and deleted_at is null;

-- Tarif limiti "storage_mb" (bo'lsa) bilan solishtirish uchun foydalanish: yuklangan fayllar hajmi, MB (yuqoriga yaxlitlangan)
create or replace function org_usage(p_org uuid) returns jsonb language sql stable security definer set search_path = pg_catalog, public as $$
  select jsonb_build_object(
    'users', (select count(*) from memberships where org_id = p_org)
           + (select count(*) from invites i where i.org_id = p_org and i.accepted_at is null and i.expires_at > now()
                and not exists (select 1 from memberships m join users u on u.id = m.user_id where m.org_id = p_org and lower(u.email) = lower(i.email))),
    'members', (select count(*) from memberships where org_id = p_org),
    'customers', (select count(*) from customers where org_id = p_org and deleted_at is null),
    'pipelines', greatest(1, (select count(*) from pipelines where org_id = p_org and archived_at is null)),
    'storage_mb', (select ceil(coalesce(sum(size), 0) / 1048576.0)::bigint from documents where org_id = p_org and storage_key is not null and deleted_at is null))
$$;

-- ---------- korxona holati: active → deleting (kutish) → purged (tozalangan, faqat platforma hisob-kitobi uchun qoldiq) ----------
alter table organizations
  add column status text not null default 'active' check (status in ('active','deleting','purging','purged')),
  add column deletion_requested_at timestamptz,
  add column deletion_requested_by uuid references users(id),
  add column purge_after timestamptz,
  add constraint organizations_deleting_has_date check (status not in ('deleting','purging') or purge_after is not null);
create index organizations_purge_due on organizations(purge_after) where status = 'deleting';

-- ---------- foydalanuvchi: o'chirilgan (anonimlashtirilgan) holat ----------
alter table users drop constraint users_status_check;
alter table users add constraint users_status_check check (status in ('active','disabled','deleted'));

-- ---------- yangi ruxsat: to'liq eksport (Owner va Admin; maxsus rollarga ham berilishi mumkin) ----------
insert into permissions(code, description, scoped, owner_only) values
 ('org.export', 'Korxona ma''lumotlarini to''liq eksport qilish', false, false);
insert into role_permissions(role_id, permission, scope) values
 ('00000000-0000-0000-0000-0000000000a1', 'org.export', 'org'),
 ('00000000-0000-0000-0000-0000000000a2', 'org.export', 'org');

-- ---------- eksport navbati ----------
create table data_exports (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  requested_by uuid not null references users(id),
  status text not null default 'pending' check (status in ('pending','running','ready','failed','expired')),
  attempts int not null default 0,
  created_at timestamptz not null default now(),
  started_at timestamptz,
  finished_at timestamptz,
  expires_at timestamptz,
  storage_key text check (storage_key is null or storage_key ~ '^orgs/[0-9a-f]{32}/exports/[0-9a-f]{32}\.zip$'),
  size bigint check (size is null or size >= 0),
  error text check (error is null or length(error) <= 500)
);
create index data_exports_org on data_exports(org_id, created_at desc);
create index data_exports_queue on data_exports(created_at) where status in ('pending','running');
create index data_exports_expiry on data_exports(expires_at) where status = 'ready';
-- Bir korxonada bir vaqtda bitta faol eksport
create unique index data_exports_one_active on data_exports(org_id) where status in ('pending','running');
alter table data_exports enable row level security; alter table data_exports force row level security;
create policy tenant_isolation on data_exports using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on data_exports to crm_app;

-- Navbatdan bitta ishni oladi (SKIP LOCKED: bir nechta nusxa bir ishni ikki marta olmaydi). 1 soatdan ortiq "running"
-- qolgani (jarayon to'xtagan) qayta olinadi; 3 urinishdan keyin — failed.
create function claim_data_export() returns table(id uuid, org_id uuid, requested_by uuid)
language plpgsql security definer set search_path = pg_catalog, public as $$
#variable_conflict use_column
begin
  update data_exports x set status = 'failed', finished_at = now(), error = coalesce(x.error, 'Urinishlar tugadi')
   where x.status in ('pending','running') and x.attempts >= 3 and (x.status = 'pending' or x.started_at < now() - interval '1 hour');
  return query
  update data_exports d set status = 'running', attempts = d.attempts + 1, started_at = now(), error = null
   where d.id = (select x.id from data_exports x
                  where (x.status = 'pending' or (x.status = 'running' and x.started_at < now() - interval '1 hour')) and x.attempts < 3
                  order by x.created_at
                  for update skip locked limit 1)
  returning d.id, d.org_id, d.requested_by;
end $$;

-- Muddati o'tgan tayyor eksportlar (fayli o'chirilgach ilova korxona kontekstida "expired" qiladi)
create function due_expired_exports(p_limit int) returns table(id uuid, org_id uuid, storage_key text)
language sql stable security definer set search_path = pg_catalog, public as $$
  select d.id, d.org_id, d.storage_key from data_exports d where d.status = 'ready' and d.expires_at <= now() order by d.expires_at limit p_limit
$$;

-- ---------- audit: zanjir langari (eski yozuvlar saqlash muddati bo'yicha o'chirilganda zanjir tekshiruvi buzilmaydi) ----------
create table audit_anchors (
  org_id uuid primary key references organizations(id),
  prev_hash bytea not null,             -- o'chirilgan oxirgi yozuv xeshi = qolgan birinchi yozuvning prev_hash'i
  pruned_before timestamptz not null,
  deleted_total bigint not null default 0,
  updated_at timestamptz not null default now()
);
alter table audit_anchors enable row level security; alter table audit_anchors force row level security;
create policy a_select on audit_anchors for select using (org_id = app_org_id());
grant select on audit_anchors to crm_app;

-- Zanjir boshi: korxonaning oxirgi yozuvi, u bo'lmasa (hammasi muddat bo'yicha o'chgan) — langar
create or replace function audit_append(p_action text, p_entity_type text, p_entity_id text, p_data jsonb, p_ip text)
returns bigint language plpgsql security definer set search_path = pg_catalog, public as
$$
declare v_org uuid := app_org_id(); v_prev bytea; v_id bigint; v_at timestamptz := clock_timestamp(); v_data jsonb := coalesce(p_data, '{}'::jsonb);
begin
  if v_org is null then raise exception 'audit_append: korxona konteksti kerak'; end if;
  perform pg_advisory_xact_lock(hashtextextended(v_org::text, 7));
  select hash into v_prev from audit_log where org_id = v_org order by id desc limit 1;
  if not found then select prev_hash into v_prev from audit_anchors where org_id = v_org; end if;
  v_id := nextval(pg_get_serial_sequence('public.audit_log', 'id'));
  insert into audit_log(id, org_id, actor_user_id, action, entity_type, entity_id, data, ip, at, prev_hash, hash)
  values (v_id, v_org, app_user_id(), p_action, p_entity_type, p_entity_id, v_data, p_ip, v_at, v_prev,
    digest(coalesce(v_prev, ''::bytea) || audit_payload(v_id, v_org, app_user_id(), p_action, p_entity_type, p_entity_id, v_data, p_ip, v_at), 'sha256'));
  return v_id;
end $$;

create or replace function audit_verify() returns bigint language plpgsql security definer set search_path = pg_catalog, public as
$$
declare r record; v_prev bytea := (select prev_hash from audit_anchors where org_id = app_org_id());
begin
  for r in select * from audit_log where org_id = app_org_id() order by id loop
    if r.prev_hash is distinct from v_prev then return r.id; end if;
    if r.hash <> digest(coalesce(v_prev, ''::bytea) || audit_payload(r.id, r.org_id, r.actor_user_id, r.action, r.entity_type, r.entity_id, r.data, r.ip, r.at), 'sha256') then return r.id; end if;
    v_prev := r.hash;
  end loop;
  return null;
end $$;

-- Saqlash muddati: korxona sozlamasi (settings.audit_retention_years, yo'q = abadiy). Faqat shu korxonaning muddatdan eski
-- yozuvlarini o'chiradi; muddatni chaqiruvchi bermaydi — bazadagi sozlamadan o'qiladi. O'chirish o'zi ham auditga yoziladi.
create function audit_retention_purge(p_org uuid) returns bigint
language plpgsql security definer set search_path = pg_catalog, public set session_replication_role = replica as $$
declare v_years int; v_cutoff timestamptz; v_last_id bigint; v_last_hash bytea; v_n bigint;
begin
  select case when jsonb_typeof(settings->'audit_retention_years') = 'number' then (settings->>'audit_retention_years')::int end
    into v_years from organizations where id = p_org and status = 'active';
  if v_years is null or v_years < 1 then return 0; end if;
  v_cutoff := now() - make_interval(years => v_years);
  perform pg_advisory_xact_lock(hashtextextended(p_org::text, 7));
  select id, hash into v_last_id, v_last_hash from audit_log where org_id = p_org and at < v_cutoff order by id desc limit 1;
  if v_last_id is null then return 0; end if;
  delete from audit_log where org_id = p_org and id <= v_last_id;
  get diagnostics v_n = row_count;
  insert into audit_anchors(org_id, prev_hash, pruned_before, deleted_total) values (p_org, v_last_hash, v_cutoff, v_n)
  on conflict (org_id) do update set prev_hash = excluded.prev_hash, pruned_before = excluded.pruned_before,
    deleted_total = audit_anchors.deleted_total + excluded.deleted_total, updated_at = now();
  perform set_config('app.org_id', p_org::text, true);
  perform set_config('app.user_id', '', true);
  perform audit_append('audit.retention_applied', 'audit_log', null, jsonb_build_object('deleted', v_n, 'before', v_cutoff, 'years', v_years), null);
  perform set_config('app.org_id', '', true);
  return v_n;
end $$;

create function audit_retention_orgs() returns setof uuid
language sql stable security definer set search_path = pg_catalog, public as $$
  select id from organizations where status = 'active' and jsonb_typeof(settings->'audit_retention_years') = 'number'
$$;

-- ---------- korxonani o'chirish ----------
-- 'purging' — tozalash boshlangan (fayllar o'chirilmoqda), lekin tugamagan: qayta urinish uchun ham qaytariladi
create function org_deletion_due(p_limit int) returns setof uuid
language sql stable security definer set search_path = pg_catalog, public as $$
  select id from organizations where (status = 'deleting' and purge_after <= now()) or status = 'purging'
   order by purge_after limit p_limit
$$;

-- Tozalashni atomar egallash: muddati o'tgan 'deleting' → 'purging' (qator qulfi ostida). Shundan keyin bekor qilib
-- bo'lmaydi; fayllar faqat egallash muvaffaqiyatli bo'lgandan keyin o'chiriladi. Allaqachon 'purging' — davom ettirish.
create function org_purge_claim(p_org uuid) returns boolean
language plpgsql security definer set search_path = pg_catalog, public as $$
declare v_status text;
begin
  select status into v_status from organizations where id = p_org for update;
  if v_status = 'purging' then return true; end if;
  update organizations set status = 'purging' where id = p_org and status = 'deleting' and purge_after <= now();
  return found;
end $$;

-- Korxonaning barcha ma'lumotini o'chiradi (audit ham). Faqat muddati yetgan "deleting" korxona uchun ishlaydi:
-- ixtiyoriy id bilan chaqirilsa ham hech narsa qilmaydi. Platforma hisob-kitobi (obuna hisoblari, to'lovlar, platforma
-- admini jurnali) korxonaga emas, platformaga tegishli — ular va korxona qatori (holati "purged") qoladi.
create function org_purge(p_org uuid) returns jsonb
language plpgsql security definer set search_path = pg_catalog, public set session_replication_role = replica as $$
declare r record; v_n bigint; v_counts jsonb := '{}'::jsonb;
begin
  perform 1 from organizations where id = p_org and status = 'purging' for update;
  if not found then return null; end if;
  delete from role_permissions where role_id in (select id from roles where org_id = p_org);
  update sessions set org_id = null where org_id = p_org;
  for r in select c.relname from pg_class c
             join pg_namespace n on n.oid = c.relnamespace and n.nspname = 'public'
             join pg_attribute a on a.attrelid = c.oid and a.attname = 'org_id' and not a.attisdropped
            where c.relkind = 'r'
              and c.relname not in ('organizations', 'sessions', 'platform_audit', 'billing_invoices', 'payment_transactions')
            order by c.relname loop
    execute format('delete from public.%I where org_id = $1', r.relname) using p_org;
    get diagnostics v_n = row_count;
    if v_n > 0 then v_counts := v_counts || jsonb_build_object(r.relname, v_n); end if;
  end loop;
  update organizations set status = 'purged', deleted_at = coalesce(deleted_at, now()), settings = '{}'::jsonb where id = p_org;
  return v_counts;
end $$;

-- Platforma admini: o'chirilish kutilayotgan va tozalangan korxonalar
create function platform_org_deletions(p_limit int)
returns table(id uuid, name text, status text, requested_at timestamptz, purge_after timestamptz, requested_by_email text, purged_at timestamptz)
language sql stable security definer set search_path = pg_catalog, public as $$
  select o.id, o.name, o.status, o.deletion_requested_at, o.purge_after, u.email::text,
         case when o.status = 'purged' then o.deleted_at end
    from organizations o left join users u on u.id = o.deletion_requested_by
   where o.status in ('deleting', 'purging', 'purged')
   order by (o.status <> 'purged') desc, coalesce(o.purge_after, o.deleted_at) desc
   limit p_limit
$$;

-- ---------- foydalanuvchining o'z hisobini o'chirishi ----------
-- Audit yozuvlari qoladi: foydalanuvchi emaili ma'lumot ichida almashtiriladi, uning amallaridagi IP o'chiriladi va
-- shu nuqtadan zanjir qayta hisoblanadi (ichki funksiya, ilova roli to'g'ridan-to'g'ri chaqira olmaydi).
-- jsonb ichidagi faqat butun satr qiymatlari (katta-kichik harf farqisiz) almashtiriladi; qism-satrlar va kalitlar tegilmaydi
create function jsonb_replace_string_value(j jsonb, p_match text, p_repl text) returns jsonb
language sql immutable set search_path = pg_catalog, public as $$
  select case jsonb_typeof(j)
    when 'string' then case when lower(j #>> '{}') = lower(p_match) then to_jsonb(p_repl) else j end
    when 'object' then coalesce((select jsonb_object_agg(e.key, jsonb_replace_string_value(e.value, p_match, p_repl)) from jsonb_each(j) e), '{}'::jsonb)
    when 'array' then coalesce((select jsonb_agg(jsonb_replace_string_value(e.value, p_match, p_repl) order by e.ord)
                                  from jsonb_array_elements(j) with ordinality e(value, ord)), '[]'::jsonb)
    else j end
$$;

-- Faqat foydalanuvchi a'zo bo'lgan (p_orgs) korxonalar jurnalida: uning amallaridagi IP o'chiriladi, emailga teng satr
-- qiymatlari almashtiriladi, o'zgargan birinchi qatordan zanjir qayta hisoblanadi va "audit.anonymized" yozuvi qo'shiladi.
create function audit_anonymize_user(p_user uuid, p_email text, p_replacement text, p_orgs uuid[]) returns void
language plpgsql security definer set search_path = pg_catalog, public set session_replication_role = replica as $$
declare v_org uuid; v_min bigint; v_n bigint; v_prev bytea; r record;
  v_mail boolean := coalesce(p_email, '') <> '';
begin
  for v_org in select distinct o from unnest(coalesce(p_orgs, '{}'::uuid[])) o where o is not null loop
    perform pg_advisory_xact_lock(hashtextextended(v_org::text, 7));
    with u as (
      update audit_log a set
        data = case when v_mail then jsonb_replace_string_value(a.data, p_email, p_replacement) else a.data end,
        ip = case when a.actor_user_id = p_user then null else a.ip end
       where a.org_id = v_org
         and ((a.actor_user_id = p_user and a.ip is not null)
           or (v_mail and jsonb_replace_string_value(a.data, p_email, p_replacement) is distinct from a.data))
      returning a.id)
    select count(*), min(id) into v_n, v_min from u;
    if v_n = 0 then continue; end if;
    select a.hash into v_prev from audit_log a where a.org_id = v_org and a.id < v_min order by a.id desc limit 1;
    if not found then select prev_hash into v_prev from audit_anchors where org_id = v_org; end if;
    for r in select * from audit_log a where a.org_id = v_org and a.id >= v_min order by a.id loop
      update audit_log set prev_hash = v_prev,
             hash = digest(coalesce(v_prev, ''::bytea) || audit_payload(r.id, r.org_id, r.actor_user_id, r.action, r.entity_type, r.entity_id, r.data, r.ip, r.at), 'sha256')
       where id = r.id returning hash into v_prev;
    end loop;
    perform set_config('app.org_id', v_org::text, true);
    perform audit_append('audit.anonymized', 'user', p_user::text, jsonb_build_object('rows', v_n, 'rehashedFromId', v_min), null);
  end loop;
  perform set_config('app.org_id', '', true);
end $$;

-- Faqat o'z hisobi (app.user_id) va faol korxonada Owner bo'lmasa. A'zoliklar, bildirishnomalar, ulanishlar o'chiriladi,
-- sessiyalar va API kalitlar bekor qilinadi, foydalanuvchi qatori anonimlashtiriladi (boshqa jadvallardagi havolalar buzilmaydi).
create function user_delete_account(p_user uuid) returns void
language plpgsql security definer set search_path = pg_catalog, public as $$
declare v_email text; v_org uuid; v_orgs uuid[]; v_anon text := 'deleted-' || replace(p_user::text, '-', '') || '@deleted.invalid';
begin
  if p_user is null or p_user is distinct from app_user_id() then
    raise exception 'user_delete_account: faqat o''z hisobi' using errcode = '42501';
  end if;
  select email::text into v_email from users where id = p_user and status <> 'deleted' for update;
  if not found then raise exception 'user_delete_account: foydalanuvchi topilmadi' using errcode = '22023'; end if;
  if exists (select 1 from memberships m join organizations o on o.id = m.org_id
              where m.user_id = p_user and m.is_owner and o.status = 'active') then
    raise exception 'user_delete_account: korxona egasi' using errcode = '55000';
  end if;
  -- a'zo bo'lgan (hozir yoki avval — jurnalda amali bor) korxonalar; boshqa korxonalar jurnali tegilmaydi
  select array_agg(distinct x) into v_orgs from (
    select m.org_id as x from memberships m where m.user_id = p_user
    union select a.org_id from audit_log a where a.actor_user_id = p_user) q;
  for v_org in select m.org_id from memberships m where m.user_id = p_user loop
    perform set_config('app.org_id', v_org::text, true);
    perform set_config('app.user_id', p_user::text, true);
    delete from chat_members where org_id = v_org and user_id = p_user;
    perform audit_append('member.account_deleted', 'user', p_user::text, '{}'::jsonb, null);
  end loop;
  perform set_config('app.org_id', '', true);
  delete from memberships where user_id = p_user;
  delete from notifications where user_id = p_user;
  delete from user_telegram where user_id = p_user;
  delete from telegram_link_codes where user_id = p_user;
  delete from pbx_extensions where user_id = p_user;
  delete from email_tokens where user_id = p_user;
  delete from recovery_codes where user_id = p_user;
  delete from invites where email = v_email::citext and accepted_at is null;
  update api_keys set revoked_at = coalesce(revoked_at, now()) where created_by = p_user;
  update sessions set revoked_at = coalesce(revoked_at, now()) where user_id = p_user;
  update users set email = v_anon, name = 'O''chirilgan foydalanuvchi', password_hash = '!deleted', status = 'deleted',
         email_verified_at = null, totp_secret_enc = null, totp_enabled = false, failed_logins = 0, locked_until = null
   where id = p_user;
  perform audit_anonymize_user(p_user, v_email, v_anon, v_orgs);
end $$;

-- ---------- huquqlar ----------
revoke all on function claim_data_export(), due_expired_exports(int), audit_retention_purge(uuid), audit_retention_orgs(),
  org_deletion_due(int), org_purge_claim(uuid), org_purge(uuid), platform_org_deletions(int), audit_anonymize_user(uuid, text, text, uuid[]),
  jsonb_replace_string_value(jsonb, text, text), user_delete_account(uuid) from public;
grant execute on function claim_data_export(), due_expired_exports(int), audit_retention_purge(uuid), audit_retention_orgs(),
  org_deletion_due(int), org_purge_claim(uuid), org_purge(uuid), platform_org_deletions(int), user_delete_account(uuid) to crm_app;
-- audit_append/audit_verify qayta yaratildi: huquqlar saqlanadi, lekin aniq qilib takrorlaymiz
grant execute on function audit_append(text,text,text,jsonb,text), audit_verify() to crm_app;
