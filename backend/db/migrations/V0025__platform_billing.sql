-- Platforma administratori (korxonalar, tariflar, tizim holati) va obuna to'lovlari (Payme, Click).
-- Platforma funksiyalari security definer: ilova kodi faqat platforma admini tekshiruvidan keyin chaqiradi
-- (admin = Platform:AdminEmails dagi email + yoqilgan 2FA). Har bir o'zgarish platform_audit ga yoziladi.

-- ---------- obuna muddati ----------
alter table org_subscriptions add column paid_until timestamptz;

-- To'langan muddat tugasa — bepul tarif (ma'lumot o'chmaydi, faqat imkoniyatlar cheklanadi)
create or replace function org_plan(p_org uuid) returns jsonb language sql stable security definer set search_path = public, pg_temp as $$
  with s as (select * from org_subscriptions where org_id = p_org),
       eff as (
         select case when s.status = 'canceled' or (s.status = 'trial' and s.trial_ends_at <= now())
                          or (s.status = 'active' and s.paid_until is not null and s.paid_until <= now()) then 'free' else s.plan_code end as code,
                s.status, s.trial_ends_at, s.plan_code, s.paid_until
           from s
         union all select 'free', 'active', null, 'free', null where not exists (select 1 from s))
  select jsonb_build_object('code', p.code, 'name', p.name, 'rank', p.rank, 'limits', p.limits, 'features', to_jsonb(p.features),
                            'status', case when eff.code <> eff.plan_code then 'expired' else eff.status end,
                            'subscribedPlan', eff.plan_code, 'trialEndsAt', eff.trial_ends_at, 'paidUntil', eff.paid_until)
    from eff join plans p on p.code = eff.code
$$;

-- ---------- obuna hisoblari va to'lov tranzaksiyalari ----------
create table billing_invoices (
  id uuid primary key default gen_random_uuid(),
  number bigserial unique,
  org_id uuid not null references organizations(id),
  plan_code text not null references plans(code),
  months int not null check (months between 1 and 24),
  amount_uzs numeric(18,2) not null check (amount_uzs > 0),
  status text not null default 'pending' check (status in ('pending', 'paid', 'cancelled', 'refunded')),
  provider text check (provider in ('payme', 'click', 'manual')),
  created_by uuid not null references users(id),
  created_at timestamptz not null default now(),
  paid_at timestamptz,
  period_start timestamptz,
  period_end timestamptz
);
create index billing_invoices_org on billing_invoices(org_id, created_at desc);
alter table billing_invoices enable row level security; alter table billing_invoices force row level security;
create policy tenant_isolation on billing_invoices using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on billing_invoices to current_user using (true) with check (true);
grant select, insert, update on billing_invoices to crm_app;
grant usage on sequence billing_invoices_number_seq to crm_app;

create table payment_transactions (
  id bigserial primary key,
  org_id uuid not null references organizations(id),
  invoice_id uuid not null references billing_invoices(id),
  provider text not null check (provider in ('payme', 'click')),
  external_id text not null check (length(external_id) between 1 and 100),
  amount_tiyin bigint not null,
  state int not null,                    -- Payme: 1 yaratilgan, 2 bajarilgan, -1 bekor (bajarilmasdan), -2 bekor (bajarilgandan keyin)
  provider_time bigint,                  -- Payme "time" (ms)
  create_time bigint not null,           -- ms
  perform_time bigint not null default 0,
  cancel_time bigint not null default 0,
  reason int,
  unique (provider, external_id)
);
create index payment_transactions_invoice on payment_transactions(invoice_id);
create index payment_transactions_time on payment_transactions(provider, create_time);
alter table payment_transactions enable row level security; alter table payment_transactions force row level security;
create policy tenant_isolation on payment_transactions using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on payment_transactions to current_user using (true) with check (true);
grant select, insert, update on payment_transactions to crm_app;
grant usage on sequence payment_transactions_id_seq to crm_app;

-- To'lov provayderi so'rovi korxonasiz keladi: hisob/tranzaksiya qaysi korxonaniki ekanini topish
create function billing_invoice_owner(p_id uuid) returns table(org_id uuid, created_by uuid)
language sql stable security definer set search_path = public, pg_temp as $$
  select org_id, created_by from billing_invoices where id = p_id
$$;
create function payment_tx_owner(p_provider text, p_external text) returns table(org_id uuid, created_by uuid)
language sql stable security definer set search_path = public, pg_temp as $$
  select t.org_id, i.created_by from payment_transactions t join billing_invoices i on i.id = t.invoice_id
   where t.provider = p_provider and t.external_id = p_external
$$;
create function billing_invoices_by_number(p_number bigint) returns table(id uuid)
language sql stable security definer set search_path = public, pg_temp as $$
  select id from billing_invoices where number = p_number
$$;
create function billing_invoice_number(p_id uuid) returns table(number bigint)
language sql stable security definer set search_path = public, pg_temp as $$
  select number from billing_invoices where id = p_id
$$;
-- Payme GetStatement: barcha korxonalar bo'yicha davr
create function payment_statement(p_provider text, p_from bigint, p_to bigint)
returns table(external_id text, provider_time bigint, amount_tiyin bigint, invoice_id uuid, create_time bigint, perform_time bigint, cancel_time bigint, id bigint, state int, reason int)
language sql stable security definer set search_path = public, pg_temp as $$
  select external_id, provider_time, amount_tiyin, invoice_id, create_time, perform_time, cancel_time, id, state, reason
    from payment_transactions where provider = p_provider and provider_time between p_from and p_to order by provider_time
$$;

-- To'lov tasdiqlandi: obuna uzaytiriladi (idempotent — faqat pending hisob)
create function billing_apply_payment(p_invoice uuid, p_provider text) returns void
language plpgsql security definer set search_path = public, pg_temp as $$
declare inv billing_invoices; start_at timestamptz;
begin
  select * into inv from billing_invoices where id = p_invoice for update;
  if inv.status <> 'pending' then return; end if;
  select greatest(now(), coalesce(case when s.plan_code = inv.plan_code and s.status = 'active' then s.paid_until end, now())) into start_at
    from org_subscriptions s where s.org_id = inv.org_id;
  start_at := coalesce(start_at, now());
  update billing_invoices set status = 'paid', provider = p_provider, paid_at = now(), period_start = start_at,
         period_end = start_at + make_interval(months => inv.months) where id = p_invoice;
  insert into org_subscriptions(org_id, plan_code, status, paid_until, note)
  values (inv.org_id, inv.plan_code, 'active', start_at + make_interval(months => inv.months), 'paid')
  on conflict (org_id) do update set plan_code = excluded.plan_code, status = 'active', trial_ends_at = null,
    paid_until = excluded.paid_until, note = 'paid', updated_at = now();
end $$;

-- To'lov qaytarildi (Payme bajarilgandan keyin bekor qilish): shu hisob bergan muddat olib tashlanadi
create function billing_revert_payment(p_invoice uuid) returns void
language plpgsql security definer set search_path = public, pg_temp as $$
declare inv billing_invoices;
begin
  select * into inv from billing_invoices where id = p_invoice for update;
  if inv.status <> 'paid' then return; end if;
  update billing_invoices set status = 'refunded' where id = p_invoice;
  update org_subscriptions set paid_until = greatest(now(), paid_until - make_interval(months => inv.months)), updated_at = now()
   where org_id = inv.org_id and plan_code = inv.plan_code and paid_until is not null;
end $$;

revoke all on function billing_invoices_by_number(bigint), billing_invoice_number(uuid) from public;
grant execute on function billing_invoices_by_number(bigint), billing_invoice_number(uuid) to crm_app;
revoke all on function billing_invoice_owner(uuid), payment_tx_owner(text, text), payment_statement(text, bigint, bigint),
  billing_apply_payment(uuid, text), billing_revert_payment(uuid) from public;
grant execute on function billing_invoice_owner(uuid), payment_tx_owner(text, text), payment_statement(text, bigint, bigint),
  billing_apply_payment(uuid, text), billing_revert_payment(uuid) to crm_app;

-- ---------- platforma admini ----------
create table platform_audit (
  id bigserial primary key,
  admin_user_id uuid not null references users(id),
  action text not null,
  org_id uuid references organizations(id),
  data jsonb,
  ip text,
  created_at timestamptz not null default now()
);
revoke all on platform_audit from public;
-- Ilova roli to'g'ridan-to'g'ri o'qiy olmaydi (faqat platform_* funksiyalari orqali): RLS + faqat egasi siyosati
alter table platform_audit enable row level security; alter table platform_audit force row level security;
create policy owner_all on platform_audit to current_user using (true) with check (true);

-- ---------- korxonalar ro'yxati va tafsiloti ----------
create function platform_orgs(p_query text, p_limit int, p_offset int)
returns table(id uuid, name text, created_at timestamptz, plan_code text, status text, trial_ends_at timestamptz, paid_until timestamptz,
              members bigint, customers bigint, leads bigint, deals bigint, last_activity timestamptz, total bigint)
language sql stable security definer set search_path = public, pg_temp as $$
  select o.id, o.name, o.created_at, s.plan_code, s.status, s.trial_ends_at, s.paid_until,
         (select count(*) from memberships m where m.org_id = o.id and m.status = 'active'),
         (select count(*) from customers c where c.org_id = o.id and c.deleted_at is null),
         (select count(*) from leads l where l.org_id = o.id and l.deleted_at is null),
         (select count(*) from deals d where d.org_id = o.id and d.deleted_at is null),
         (select max(a.at) from audit_log a where a.org_id = o.id),
         count(*) over ()
    from organizations o left join org_subscriptions s on s.org_id = o.id
   where o.deleted_at is null and (p_query is null or o.name ilike '%' || p_query || '%'
         or exists (select 1 from memberships m join users u on u.id = m.user_id where m.org_id = o.id and m.is_owner and u.email ilike '%' || p_query || '%'))
   order by o.created_at desc
   limit p_limit offset p_offset
$$;

create function platform_org_members(p_org uuid)
returns table(user_id uuid, name text, email text, is_owner boolean, status text, mfa boolean, joined_at timestamptz)
language sql stable security definer set search_path = public, pg_temp as $$
  select u.id, u.name, u.email::text, m.is_owner, m.status, u.totp_enabled, m.created_at
    from memberships m join users u on u.id = m.user_id where m.org_id = p_org order by m.is_owner desc, m.created_at
$$;

-- Tarif/holat/sinov muddatini o'zgartirish (admin)
create function platform_set_subscription(p_admin uuid, p_org uuid, p_plan text, p_status text, p_trial_ends timestamptz, p_paid_until timestamptz, p_note text, p_ip text)
returns void language plpgsql security definer set search_path = public, pg_temp as $$
begin
  if not exists (select 1 from plans where code = p_plan) then raise exception 'unknown plan %', p_plan using errcode = '22023'; end if;
  insert into org_subscriptions(org_id, plan_code, status, trial_ends_at, paid_until, note)
  values (p_org, p_plan, p_status, p_trial_ends, p_paid_until, p_note)
  on conflict (org_id) do update set plan_code = excluded.plan_code, status = excluded.status, trial_ends_at = excluded.trial_ends_at,
    paid_until = excluded.paid_until, note = coalesce(excluded.note, org_subscriptions.note), updated_at = now();
  insert into platform_audit(admin_user_id, action, org_id, data, ip)
  values (p_admin, 'subscription.set', p_org, jsonb_build_object('plan', p_plan, 'status', p_status, 'trialEndsAt', p_trial_ends, 'paidUntil', p_paid_until, 'note', p_note), p_ip);
end $$;

create function platform_update_plan(p_admin uuid, p_code text, p_name text, p_limits jsonb, p_features text[], p_price numeric, p_public boolean, p_ip text)
returns void language plpgsql security definer set search_path = public, pg_temp as $$
begin
  update plans set name = coalesce(p_name, name), limits = coalesce(p_limits, limits), features = coalesce(p_features, features),
         price_monthly_uzs = p_price, is_public = coalesce(p_public, is_public) where code = p_code;
  if not found then raise exception 'unknown plan %', p_code using errcode = '22023'; end if;
  insert into platform_audit(admin_user_id, action, data, ip)
  values (p_admin, 'plan.update', jsonb_build_object('code', p_code, 'name', p_name, 'limits', p_limits, 'features', p_features, 'price', p_price, 'public', p_public), p_ip);
end $$;

-- Tizim holati: navbatlar, hajm
create function platform_health() returns jsonb language sql stable security definer set search_path = public, pg_temp as $$
  select jsonb_build_object(
    'dbSizeBytes', pg_database_size(current_database()),
    'orgs', (select count(*) from organizations where deleted_at is null),
    'users', (select count(*) from users where status = 'active'),
    'activeSessions', (select count(*) from sessions where revoked_at is null and expires_at > now()),
    'queues', jsonb_build_object(
      'webhooksPending', (select count(*) from webhook_deliveries where status = 'pending'),
      'webhooksFailed24h', (select count(*) from webhook_deliveries where status = 'failed' and created_at > now() - interval '1 day'),
      'automationPending', (select count(*) from automation_events where processed_at is null and attempts < 3),
      'automationStuck', (select count(*) from automation_events where processed_at is null and attempts >= 3),
      'automationErrors24h', (select count(*) from automation_runs where status = 'error' and created_at > now() - interval '1 day'),
      'emailPending', (select count(*) from notifications where emailed_at is null and read_at is null and email_attempts < 3 and created_at > now() - interval '1 day'),
      'telegramPending', (select count(*) from notifications where tg_sent_at is null and tg_attempts between 1 and 2)),
    'payments', jsonb_build_object(
      'paid30d', (select coalesce(sum(amount_uzs), 0) from billing_invoices where status = 'paid' and paid_at > now() - interval '30 days'),
      'pending', (select count(*) from billing_invoices where status = 'pending')),
    'now', now())
$$;

create function platform_audit_list(p_limit int)
returns table(id bigint, admin_email text, action text, org_id uuid, org_name text, data jsonb, ip text, created_at timestamptz)
language sql stable security definer set search_path = public, pg_temp as $$
  select a.id, u.email::text, a.action, a.org_id, o.name, a.data, a.ip, a.created_at
    from platform_audit a join users u on u.id = a.admin_user_id left join organizations o on o.id = a.org_id
   order by a.id desc limit p_limit
$$;
create function platform_user_flags(p_user uuid) returns table(email text, mfa boolean)
language sql stable security definer set search_path = public, pg_temp as $$
  select email::text, totp_enabled from users where id = p_user and status = 'active'
$$;
create function platform_plans() returns table(code text, name text, rank int, limits jsonb, features text[], price numeric, is_public boolean, orgs bigint)
language sql stable security definer set search_path = public, pg_temp as $$
  select p.code, p.name, p.rank, p.limits, p.features, p.price_monthly_uzs, p.is_public,
         (select count(*) from org_subscriptions s where s.plan_code = p.code) from plans p order by p.sort, p.rank
$$;
revoke all on function platform_audit_list(int), platform_user_flags(uuid), platform_plans() from public;
grant execute on function platform_audit_list(int), platform_user_flags(uuid), platform_plans() to crm_app;

revoke all on function platform_orgs(text, int, int), platform_org_members(uuid), platform_set_subscription(uuid, uuid, text, text, timestamptz, timestamptz, text, text),
  platform_update_plan(uuid, text, text, jsonb, text[], numeric, boolean, text), platform_health() from public;
grant execute on function platform_orgs(text, int, int), platform_org_members(uuid), platform_set_subscription(uuid, uuid, text, text, timestamptz, timestamptz, text, text),
  platform_update_plan(uuid, text, text, jsonb, text[], numeric, boolean, text), platform_health() to crm_app;
