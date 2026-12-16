-- Integratsiyalar poydevori: API kalitlari (tashqi dastur CRM'ga ulanadi), tashqi xizmat ulanishlari (shifrlangan kalitlar),
-- webhooklar (CRM hodisani tashqi manzilga yuboradi) va ulanishlar jurnali. Hammasi korxona bo'yicha RLS ostida.

insert into permissions(code, description, scoped, owner_only) values
 ('integrations.manage', 'Integratsiyalar, API kalitlari va webhooklarni boshqarish', false, false);
insert into role_permissions(role_id, permission, scope) values
 ('00000000-0000-0000-0000-0000000000a1', 'integrations.manage', 'org'),
 ('00000000-0000-0000-0000-0000000000a2', 'integrations.manage', 'org');

-- ---------- API kalitlari ----------
-- Kalitning o'zi saqlanmaydi: faqat SHA-256 xeshi. Kalit yaratgan foydalanuvchi nomidan ishlaydi va
-- huquqi = (yaratuvchining joriy huquqi) ∩ (kalitga berilgan doiralar). Yaratuvchi a'zolikdan chiqsa kalit ishlamaydi.
create table api_keys (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  name text not null check (length(name) between 1 and 100),
  key_id text not null unique check (key_id ~ '^[a-z0-9]{12}$'),  -- kalitning ochiq qismi (ko'rsatish va chegaralash uchun)
  key_hash bytea not null unique,
  scopes text[] not null check (cardinality(scopes) between 1 and 50),
  created_by uuid not null references users(id),
  created_at timestamptz not null default now(),
  expires_at timestamptz,
  last_used_at timestamptz,
  revoked_at timestamptz
);
create index api_keys_org on api_keys(org_id, created_at desc);
alter table api_keys enable row level security; alter table api_keys force row level security;
create policy tenant_isolation on api_keys using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on api_keys to current_user using (true) with check (true);
grant select, insert on api_keys to crm_app;
grant update (revoked_at, name) on api_keys to crm_app;

-- Autentifikatsiya korxona ma'lum bo'lmasdan oldin bo'ladi: RLS'ni faqat shu funksiya chetlab o'tadi va
-- faqat amaldagi kalitni qaytaradi. last_used_at daqiqasiga ko'pi bilan bir marta yangilanadi.
create function api_key_authenticate(p_hash bytea)
returns table(id uuid, org_id uuid, created_by uuid, scopes text[])
language plpgsql security definer set search_path = public, pg_temp as $$
begin
  return query
    update api_keys k set last_used_at = now()
     where k.key_hash = p_hash and k.revoked_at is null and (k.expires_at is null or k.expires_at > now())
       and (k.last_used_at is null or k.last_used_at < now() - interval '1 minute')
    returning k.id, k.org_id, k.created_by, k.scopes;
  if not found then
    return query
      select k.id, k.org_id, k.created_by, k.scopes from api_keys k
       where k.key_hash = p_hash and k.revoked_at is null and (k.expires_at is null or k.expires_at > now());
  end if;
end $$;
revoke all on function api_key_authenticate(bytea) from public;
grant execute on function api_key_authenticate(bytea) to crm_app;

-- ---------- tashqi xizmat ulanishlari ----------
-- provider: katalogdagi kod (masalan ai_gemini, telegram_bot). secret_enc: AES-GCM (ilova kaliti bilan), brauzerga qaytmaydi.
create table integrations (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  provider text not null check (provider ~ '^[a-z0-9_]{2,40}$'),
  enabled boolean not null default true,
  config jsonb not null default '{}',
  secret_enc bytea,
  secret_hint text,                    -- masalan, kalitning oxirgi 4 belgisi
  status text not null default 'unchecked' check (status in ('unchecked','ok','error')),
  last_error text,
  last_checked_at timestamptz,
  created_by uuid references users(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  row_version int not null default 1,
  unique (org_id, provider)
);
alter table integrations enable row level security; alter table integrations force row level security;
create policy tenant_isolation on integrations using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on integrations to current_user using (true) with check (true);
grant select, insert, update, delete on integrations to crm_app;

-- ---------- ulanishlar jurnali ----------
create table integration_log (
  id bigserial primary key,
  org_id uuid not null references organizations(id),
  source text not null,                -- provider kodi yoki 'webhook'
  level text not null check (level in ('info','error')),
  message text not null check (length(message) <= 1000),
  at timestamptz not null default now()
);
create index integration_log_org on integration_log(org_id, id desc);
alter table integration_log enable row level security; alter table integration_log force row level security;
create policy tenant_isolation on integration_log using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on integration_log to current_user using (true) with check (true);
grant select, insert on integration_log to crm_app;
grant usage on sequence integration_log_id_seq to crm_app;

-- ---------- webhooklar ----------
create table webhooks (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  url text not null check (length(url) <= 500),
  events text[] not null check (cardinality(events) between 1 and 20),
  secret_enc bytea not null,            -- imzo kaliti (HMAC): yuborishda kerak, shuning uchun xesh emas, shifrlangan
  enabled boolean not null default true,
  created_by uuid references users(id),
  created_at timestamptz not null default now(),
  last_status int,
  last_delivery_at timestamptz,
  failure_count int not null default 0
);
create index webhooks_org on webhooks(org_id);
alter table webhooks enable row level security; alter table webhooks force row level security;
create policy tenant_isolation on webhooks using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on webhooks to current_user using (true) with check (true);
grant select, insert, update, delete on webhooks to crm_app;

create table webhook_deliveries (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  webhook_id uuid not null references webhooks(id) on delete cascade,
  event text not null,
  payload jsonb not null,
  status text not null default 'pending' check (status in ('pending','delivered','failed')),
  attempts int not null default 0,
  next_attempt_at timestamptz not null default now(),
  claimed_at timestamptz,
  last_status int,
  last_error text,
  created_at timestamptz not null default now(),
  delivered_at timestamptz
);
create index webhook_deliveries_pending on webhook_deliveries(next_attempt_at) where status = 'pending';
create index webhook_deliveries_hook on webhook_deliveries(webhook_id, created_at desc);
alter table webhook_deliveries enable row level security; alter table webhook_deliveries force row level security;
create policy tenant_isolation on webhook_deliveries using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on webhook_deliveries to current_user using (true) with check (true);
grant select on webhook_deliveries to crm_app;

-- Hodisalar navbatga DB trigger orqali tushadi: yozuv bilan bitta tranzaksiyada (yozuv saqlanmasa hodisa ham yo'q).
create function webhook_enqueue(p_org uuid, p_event text, p_data jsonb) returns void
language sql security definer set search_path = public, pg_temp as $$
  insert into webhook_deliveries(org_id, webhook_id, event, payload)
  select w.org_id, w.id, p_event,
         jsonb_build_object('id', gen_random_uuid(), 'event', p_event, 'occurredAt', now(), 'orgId', p_org, 'data', p_data)
    from webhooks w where w.org_id = p_org and w.enabled and p_event = any(w.events)
$$;
revoke all on function webhook_enqueue(uuid, text, jsonb) from public;

-- Ilova kodi uchun: faqat joriy korxona nomidan (boshqa korxonaga hodisa qo'sha olmaydi).
create function webhook_emit(p_event text, p_data jsonb) returns void
language sql security definer set search_path = public, pg_temp as $$
  select webhook_enqueue(app_org_id(), p_event, p_data) where app_org_id() is not null
$$;
revoke all on function webhook_emit(text, jsonb) from public;
grant execute on function webhook_emit(text, jsonb) to crm_app;

create function webhook_events() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
declare j jsonb := to_jsonb(NEW); o jsonb := case when TG_OP = 'UPDATE' then to_jsonb(OLD) else '{}'::jsonb end;
        ent text := TG_ARGV[0];
begin
  if not exists (select 1 from webhooks w where w.org_id = NEW.org_id and w.enabled) then return NEW; end if;
  -- yaratish. Faktura istisno: summasi qatorlardan keyin hisoblanadi, shuning uchun invoice.created ilova kodidan
  -- (webhook_emit) jami hisoblangach yuboriladi.
  if TG_OP = 'INSERT' then
    if ent <> 'invoice' then perform webhook_enqueue(NEW.org_id, ent || '.created', j - 'org_id' - 'row_version' - 'deleted_at'); end if;
    return NEW;
  end if;
  if o->>'deleted_at' is null and j->>'deleted_at' is not null then
    perform webhook_enqueue(NEW.org_id, ent || '.deleted', jsonb_build_object('id', NEW.id));
    return NEW;
  end if;
  if ent = 'deal' and o->>'outcome' is distinct from j->>'outcome' and j->>'outcome' in ('won','lost') then
    perform webhook_enqueue(NEW.org_id, 'deal.' || (j->>'outcome'), j - 'org_id' - 'row_version' - 'deleted_at');
  elsif ent = 'invoice' and o->>'status' is distinct from j->>'status' and j->>'status' = 'Paid' then
    perform webhook_enqueue(NEW.org_id, 'invoice.paid', j - 'org_id' - 'row_version' - 'deleted_at');
  elsif ent = 'invoice' then
    if o->>'due_date' is distinct from j->>'due_date' then
      perform webhook_enqueue(NEW.org_id, 'invoice.updated', j - 'org_id' - 'row_version' - 'deleted_at');
    end if;
  elsif j->>'deleted_at' is null and (j - 'updated_at' - 'row_version') is distinct from (o - 'updated_at' - 'row_version') then
    perform webhook_enqueue(NEW.org_id, ent || '.updated', j - 'org_id' - 'row_version' - 'deleted_at');
  end if;
  return NEW;
end $$;

create trigger webhook_customers after insert or update on customers for each row execute function webhook_events('customer');
create trigger webhook_leads     after insert or update on leads     for each row execute function webhook_events('lead');
create trigger webhook_deals     after insert or update on deals     for each row execute function webhook_events('deal');
create trigger webhook_invoices  after insert or update on invoices  for each row execute function webhook_events('invoice');
create trigger webhook_tasks     after insert or update on tasks     for each row execute function webhook_events('task');
create trigger webhook_products  after insert or update on products  for each row execute function webhook_events('product');

-- Fon jarayoni barcha korxonalardan navbat oladi (SKIP LOCKED: bir nechta nusxa takror yubormaydi).
create function claim_webhook_deliveries(p_limit int)
returns table(id uuid, org_id uuid, webhook_id uuid, url text, secret_enc bytea, event text, payload jsonb, attempts int)
language sql security definer set search_path = public, pg_temp as $$
  with picked as (
    select d.id from webhook_deliveries d join webhooks w on w.id = d.webhook_id and w.enabled
     where d.status = 'pending' and d.next_attempt_at <= now()
       and (d.claimed_at is null or d.claimed_at < now() - interval '2 minutes')
     order by d.next_attempt_at limit p_limit
     for update of d skip locked
  ), claimed as (
    update webhook_deliveries d set claimed_at = now(), attempts = d.attempts + 1 from picked p where d.id = p.id returning d.*
  )
  select c.id, c.org_id, c.webhook_id, w.url, w.secret_enc, c.event, c.payload, c.attempts
    from claimed c join webhooks w on w.id = c.webhook_id
$$;

-- Natija: muvaffaqiyat yoki keyingi urinish (1m, 5m, 30m, 2s, 6s), 6-urinishdan keyin 'failed'.
create function finish_webhook_delivery(p_id uuid, p_ok boolean, p_status int, p_error text) returns void
language plpgsql security definer set search_path = public, pg_temp as $$
declare d webhook_deliveries;
begin
  select * into d from webhook_deliveries where id = p_id;
  if not found then return; end if;
  if p_ok then
    update webhook_deliveries set status = 'delivered', delivered_at = now(), last_status = p_status, last_error = null, claimed_at = null where id = p_id;
    update webhooks set last_status = p_status, last_delivery_at = now(), failure_count = 0 where id = d.webhook_id;
  else
    update webhook_deliveries
       set status = case when d.attempts >= 6 then 'failed' else 'pending' end,
           next_attempt_at = now() + (array[interval '1 minute', interval '5 minutes', interval '30 minutes', interval '2 hours', interval '6 hours', interval '6 hours'])[least(d.attempts, 6)],
           last_status = p_status, last_error = left(p_error, 500), claimed_at = null
     where id = p_id;
    update webhooks set last_status = p_status, last_delivery_at = now(), failure_count = failure_count + 1 where id = d.webhook_id;
    if d.attempts >= 6 then
      insert into integration_log(org_id, source, level, message)
      values (d.org_id, 'webhook', 'error', left('Webhook yetkazilmadi (' || d.event || '): ' || coalesce(p_error, 'HTTP ' || p_status), 1000));
    end if;
  end if;
end $$;

revoke all on function claim_webhook_deliveries(int), finish_webhook_delivery(uuid, boolean, int, text) from public;
grant execute on function claim_webhook_deliveries(int), finish_webhook_delivery(uuid, boolean, int, text) to crm_app;

-- Sinov hodisasi: faqat joriy korxonaning webhooki uchun (topilmasa false).
create function webhook_ping(p_webhook uuid) returns boolean
language plpgsql security definer set search_path = public, pg_temp as $$
begin
  insert into webhook_deliveries(org_id, webhook_id, event, payload)
  select w.org_id, w.id, 'ping', jsonb_build_object('id', gen_random_uuid(), 'event', 'ping', 'occurredAt', now(), 'orgId', w.org_id, 'data', '{}'::jsonb)
    from webhooks w where w.id = p_webhook and w.org_id = app_org_id();
  return found;
end $$;
revoke all on function webhook_ping(uuid) from public;
grant execute on function webhook_ping(uuid) to crm_app;
