-- Shaxs, korxona, a'zolik, sessiya. users/organizations/sessions global; memberships RLS ostida.

create table users (
  id uuid primary key default gen_random_uuid(),
  email citext not null unique,
  name text not null,
  password_hash text not null,
  email_verified_at timestamptz,
  status text not null default 'active' check (status in ('active','disabled')),
  failed_logins int not null default 0,
  locked_until timestamptz,
  created_at timestamptz not null default now()
);

create table organizations (
  id uuid primary key default gen_random_uuid(),
  name text not null,
  plan text not null default 'trial',
  subscription_status text not null default 'trialing',
  trial_ends_at timestamptz not null default now() + interval '14 days',
  settings jsonb not null default '{"mfa_required":false,"cross_org_tasks_enabled":true,"team_scope_includes_children":true}',
  created_at timestamptz not null default now(),
  deleted_at timestamptz
);

create table memberships (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  role_key text not null check (role_key in ('owner','admin','manager','sales','accountant','viewer')),
  is_owner boolean not null default false,
  status text not null default 'active' check (status in ('active','suspended')),
  created_at timestamptz not null default now(),
  unique (org_id, user_id),
  check (is_owner = (role_key = 'owner'))
);
-- Har korxonada faqat bitta Owner (baza darajasida kafolat)
create unique index one_owner_per_org on memberships(org_id) where is_owner;
create index memberships_user on memberships(user_id);

alter table memberships enable row level security;
alter table memberships force row level security;
-- O'qish: joriy korxona yoki foydalanuvchining o'z a'zoliklari (korxona tanlash uchun). Yozish: faqat joriy korxona.
create policy m_select on memberships for select using (org_id = app_org_id() or user_id = app_user_id());
create policy m_insert on memberships for insert with check (org_id = app_org_id());
create policy m_update on memberships for update using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy m_delete on memberships for delete using (org_id = app_org_id());

create table sessions (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references users(id),
  family_id uuid not null,
  org_id uuid references organizations(id),
  refresh_hash bytea not null unique,
  created_at timestamptz not null default now(),
  expires_at timestamptz not null,
  revoked_at timestamptz,
  ip inet,
  user_agent text
);
create index sessions_user on sessions(user_id);
create index sessions_family on sessions(family_id);

grant select, insert, update on users, organizations, sessions to crm_app;
grant select, insert, update, delete on memberships to crm_app;
