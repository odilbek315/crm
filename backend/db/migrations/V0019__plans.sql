-- Tariflar (obuna darajalari). Limitlar va imkoniyatlar bazada — kodni o'zgartirmasdan sozlanadi.
-- To'lov hali yo'q (9-bosqich): tarifni platforma administratori o'zgartiradi.

create table plans (
  code text primary key check (code ~ '^[a-z0-9_]{2,30}$'),
  name text not null,
  rank int not null unique,                 -- integratsiya katalogidagi "tier" bilan solishtirish uchun
  limits jsonb not null default '{}',       -- {"users": 3, "customers": 500, "pipelines": 1} ; null/yo'q = cheksiz
  features text[] not null default '{}',
  price_monthly_uzs numeric(18,2),          -- ko'rsatish uchun; to'lov 9-bosqichda
  is_public boolean not null default true,
  sort int not null default 0
);
grant select on plans to crm_app;

insert into plans(code, name, rank, limits, features, price_monthly_uzs, sort) values
 ('free', 'Bepul', 0, '{"users": 3, "customers": 500, "pipelines": 1}', '{}', 0, 1),
 ('standard', 'Standart', 1, '{"users": 15, "customers": 10000, "pipelines": 5}',
   '{ai,custom_roles,import,automation,lead_sources,telephony,sms}', null, 2),
 ('business', 'Biznes', 2, '{}',
   '{ai,custom_roles,import,automation,lead_sources,telephony,sms,ai_own_key,api,social,einvoice,erp,external_stock,marketplace}', null, 3);

create table org_subscriptions (
  org_id uuid primary key references organizations(id),
  plan_code text not null references plans(code),
  status text not null check (status in ('trial','active','canceled')),
  trial_ends_at timestamptz,
  started_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  note text,
  check (status <> 'trial' or trial_ends_at is not null)
);
alter table org_subscriptions enable row level security; alter table org_subscriptions force row level security;
create policy tenant_isolation on org_subscriptions for select using (org_id = app_org_id());
create policy owner_all on org_subscriptions to current_user using (true) with check (true);
grant select on org_subscriptions to crm_app;

-- Mavjud korxonalar cheklanmaydi (sinovdagi ma'lumotlar), keyin qaror bilan o'zgartiriladi
insert into org_subscriptions(org_id, plan_code, status, note) select id, 'business', 'active', 'grandfathered' from organizations;

-- Yangi korxona: eng yuqori tarifda 14 kunlik sinov; tugagach — bepul tarif (to'lov bo'lmasa)
create function org_subscription_default() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
begin
  insert into org_subscriptions(org_id, plan_code, status, trial_ends_at) values (NEW.id, 'business', 'trial', now() + interval '14 days');
  return NEW;
end $$;
create trigger organizations_subscription after insert on organizations for each row execute function org_subscription_default();

-- Amaldagi tarif: sinov tugagan yoki bekor qilingan bo'lsa — bepul. Hamma joyda shu funksiya ishlatiladi.
create function org_plan(p_org uuid) returns jsonb language sql stable security definer set search_path = public, pg_temp as $$
  with s as (select * from org_subscriptions where org_id = p_org),
       eff as (
         select case when s.status = 'canceled' or (s.status = 'trial' and s.trial_ends_at <= now()) then 'free' else s.plan_code end as code,
                s.status, s.trial_ends_at, s.plan_code
           from s
         union all select 'free', 'active', null, 'free' where not exists (select 1 from s))
  select jsonb_build_object('code', p.code, 'name', p.name, 'rank', p.rank, 'limits', p.limits, 'features', to_jsonb(p.features),
                            'status', case when eff.code <> eff.plan_code then 'expired' else eff.status end,
                            'subscribedPlan', eff.plan_code, 'trialEndsAt', eff.trial_ends_at)
    from eff join plans p on p.code = eff.code
$$;
revoke all on function org_plan(uuid) from public;
grant execute on function org_plan(uuid) to crm_app;

-- Joriy foydalanish (limitlar bilan solishtirish uchun)
create function org_usage(p_org uuid) returns jsonb language sql stable security definer set search_path = public, pg_temp as $$
  select jsonb_build_object(
    'users', (select count(*) from memberships where org_id = p_org)
           + (select count(*) from invites i where i.org_id = p_org and i.accepted_at is null and i.expires_at > now()
                and not exists (select 1 from memberships m join users u on u.id = m.user_id where m.org_id = p_org and lower(u.email) = lower(i.email))),
    'members', (select count(*) from memberships where org_id = p_org),
    'customers', (select count(*) from customers where org_id = p_org and deleted_at is null),
    -- standart varonka birinchi ishlatilganda yaratiladi, shuning uchun kamida 1 deb hisoblanadi
    'pipelines', greatest(1, (select count(*) from pipelines where org_id = p_org and archived_at is null)))
$$;
revoke all on function org_usage(uuid) from public;
grant execute on function org_usage(uuid) to crm_app;
