-- Lid manbalari: kanallar ro'yxati, UTM, sayt formasi, Telegram bot, reklama xarajati (lid narxi hisoboti uchun).

-- 1) Lid: telefon (email bo'lmasligi mumkin — Telegram/qo'ng'iroq), UTM va kanal ma'lumoti, aylantirish natijasi
alter table leads alter column email drop not null;
alter table leads
  add column phone text check (phone is null or length(phone) <= 30),
  add column utm_source text check (utm_source is null or length(utm_source) <= 200),
  add column utm_medium text check (utm_medium is null or length(utm_medium) <= 200),
  add column utm_campaign text check (utm_campaign is null or length(utm_campaign) <= 200),
  add column utm_term text check (utm_term is null or length(utm_term) <= 200),
  add column utm_content text check (utm_content is null or length(utm_content) <= 200),
  add column referrer text check (referrer is null or length(referrer) <= 1000),
  add column landing_page text check (landing_page is null or length(landing_page) <= 1000),
  add column external_ref text check (external_ref is null or length(external_ref) <= 200),  -- masalan, tg:123456
  add column converted_customer_id uuid,
  add column converted_deal_id uuid;
create index leads_external_ref on leads(org_id, external_ref) where external_ref is not null and deleted_at is null;
create index leads_source_created on leads(org_id, source, created_at) where deleted_at is null;

create function leads_contact_check() returns trigger language plpgsql as $$
begin
  if NEW.email is null and coalesce(NEW.phone, '') = '' and NEW.external_ref is null then
    raise exception 'Email yoki telefon kiritilishi kerak';
  end if;
  return NEW;
end $$;
create trigger leads_contact_check_trg before insert or update of email, phone on leads for each row execute function leads_contact_check();

-- Mavjud aylantirilgan lidlar: mijozni email bo'yicha bog'lab qo'yamiz (hisobotda daromad ko'rinishi uchun)
update leads l set converted_customer_id = c.id
  from customers c
 where l.status = 'Converted' and l.converted_customer_id is null and c.org_id = l.org_id and c.email = l.email and c.deleted_at is null;

-- 2) Manbalar ro'yxati (lid.source = code)
create table lead_sources (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  code text not null check (code ~ '^[a-z0-9_]{2,40}$'),
  name text not null check (length(name) between 1 and 100),
  kind text not null default 'other' check (kind in ('website','web_form','telegram','instagram','facebook','whatsapp','phone','referral','event','ads','other')),
  is_active boolean not null default true,
  is_system boolean not null default false,  -- tizim kanali (forma, bot) — o'chirilmaydi
  created_at timestamptz not null default now(),
  unique (org_id, code)
);
alter table lead_sources enable row level security; alter table lead_sources force row level security;
create policy tenant_isolation on lead_sources using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on lead_sources to current_user using (true) with check (true);
grant select, insert, update on lead_sources to crm_app;

create function seed_lead_sources(p_org uuid) returns void language sql security definer set search_path = public, pg_temp as $$
  insert into lead_sources(org_id, code, name, kind, is_system) values
    (p_org, 'website', 'Veb-sayt', 'website', false),
    (p_org, 'web_form', 'Sayt formasi', 'web_form', true),
    (p_org, 'telegram', 'Telegram', 'telegram', true),
    (p_org, 'instagram', 'Instagram', 'instagram', false),
    (p_org, 'facebook', 'Facebook', 'facebook', false),
    (p_org, 'phone', 'Telefon qo''ng''irog''i', 'phone', false),
    (p_org, 'referral', 'Tavsiya', 'referral', false),
    (p_org, 'event', 'Ko''rgazma / tadbir', 'event', false),
    (p_org, 'other', 'Boshqa', 'other', false)
  on conflict (org_id, code) do nothing
$$;
select seed_lead_sources(id) from organizations;
create function org_seed_lead_sources() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
begin perform seed_lead_sources(NEW.id); return NEW; end $$;
create trigger organizations_lead_sources after insert on organizations for each row execute function org_seed_lead_sources();

-- 3) Reklama xarajati (oy bo'yicha, korxonaning asosiy valyutasida) — lid narxi (CPL) uchun
create table ad_spend (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  source text not null check (length(source) between 1 and 100),
  month date not null check (extract(day from month) = 1),
  amount numeric(18,2) not null check (amount >= 0),
  note text check (note is null or length(note) <= 500),
  created_by uuid references users(id),
  updated_at timestamptz not null default now(),
  unique (org_id, source, month)
);
alter table ad_spend enable row level security; alter table ad_spend force row level security;
create policy tenant_isolation on ad_spend using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on ad_spend to current_user using (true) with check (true);
grant select, insert, update, delete on ad_spend to crm_app;

-- 4) Sayt formalari (ommaviy kalit orqali tashqi saytdan lid yuboriladi)
create table web_forms (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  name text not null check (length(name) between 1 and 100),
  public_key text not null unique check (public_key ~ '^[A-Za-z0-9_-]{20,64}$'),
  source text not null default 'web_form',
  fields text[] not null default '{name,email,phone,message}',
  success_message text check (success_message is null or length(success_message) <= 500),
  redirect_url text check (redirect_url is null or (redirect_url ~ '^https://' and length(redirect_url) <= 500)),
  allowed_origins text[] not null default '{}',   -- bo'sh: istalgan sayt
  is_active boolean not null default true,
  submissions int not null default 0,
  last_submission_at timestamptz,
  created_by uuid references users(id),
  created_at timestamptz not null default now()
);
alter table web_forms enable row level security; alter table web_forms force row level security;
create policy tenant_isolation on web_forms using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on web_forms to current_user using (true) with check (true);
grant select, insert, update, delete on web_forms to crm_app;

-- Ommaviy so'rov uchun forma va korxona egasini topish (korxona konteksti hali yo'q)
create function web_form_lookup(p_key text)
returns table(form_id uuid, org_id uuid, owner_user_id uuid, source text, fields text[], success_message text, redirect_url text, allowed_origins text[], is_active boolean)
language sql stable security definer set search_path = public, pg_temp as $$
  select f.id, f.org_id, (select m.user_id from memberships m where m.org_id = f.org_id and m.is_owner limit 1),
         f.source, f.fields, f.success_message, f.redirect_url, f.allowed_origins, f.is_active
    from web_forms f where f.public_key = p_key
$$;
revoke all on function web_form_lookup(text) from public;
grant execute on function web_form_lookup(text) to crm_app;

-- 5) Integratsiyaning ommaviy kirish identifikatori (Telegram webhook manzili uchun)
alter table integrations add column hook_id text unique check (hook_id is null or hook_id ~ '^[A-Za-z0-9_-]{20,64}$');

create function integration_hook_lookup(p_provider text, p_hook text)
returns table(org_id uuid, owner_user_id uuid, enabled boolean)
language sql stable security definer set search_path = public, pg_temp as $$
  select i.org_id, (select m.user_id from memberships m where m.org_id = i.org_id and m.is_owner limit 1), i.enabled
    from integrations i where i.provider = p_provider and i.hook_id = p_hook
$$;
revoke all on function integration_hook_lookup(text, text) from public;
grant execute on function integration_hook_lookup(text, text) to crm_app;
