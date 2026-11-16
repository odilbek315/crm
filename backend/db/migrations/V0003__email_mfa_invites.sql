-- Email tokenlari (tasdiqlash, parol tiklash), MFA, takliflar

create table email_tokens (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references users(id),
  purpose text not null check (purpose in ('verify','reset')),
  token_hash bytea not null unique,
  expires_at timestamptz not null,
  used_at timestamptz,
  created_at timestamptz not null default now()
);
create index email_tokens_user on email_tokens(user_id, purpose, created_at);

alter table users
  add column totp_secret_enc bytea,
  add column totp_enabled boolean not null default false,
  add column totp_last_step bigint not null default 0;

create table recovery_codes (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references users(id),
  code_hash bytea not null,
  used_at timestamptz,
  unique (user_id, code_hash)
);

create or replace function app_invite_hash() returns bytea
language sql stable as
$$ select decode(nullif(current_setting('app.invite_hash', true), ''), 'hex') $$;

create table invites (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  email citext not null,
  role_key text not null check (role_key in ('admin','manager','sales','accountant','viewer')),
  token_hash bytea not null unique,
  expires_at timestamptz not null,
  accepted_at timestamptz,
  invited_by uuid not null references users(id),
  created_at timestamptz not null default now()
);
alter table invites enable row level security;
alter table invites force row level security;
-- Taklif tokeni egasi (hash'ni biluvchi) korxonasiz ham o'z taklifini o'qiy oladi
create policy i_select on invites for select using (org_id = app_org_id() or token_hash = app_invite_hash());
create policy i_insert on invites for insert with check (org_id = app_org_id());
create policy i_update on invites for update using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy i_delete on invites for delete using (org_id = app_org_id());

grant select, insert, update on email_tokens to crm_app;
grant select, insert, update, delete on recovery_codes to crm_app;
grant select, insert, update, delete on invites to crm_app;
