create extension if not exists citext;
create extension if not exists ltree;
create extension if not exists pgcrypto;

-- crm_app: ilova roli. RLS'ni chetlab o'tolmaydi, jadval egasi emas.
do $$ begin
  if not exists (select 1 from pg_roles where rolname = 'crm_app') then
    create role crm_app login nosuperuser nobypassrls nocreatedb nocreaterole noinherit;  -- parol migratsiyada YO'Q: Migrator uni CRM_APP_PASSWORD muhitidan o'rnatadi
  end if;
end $$;

create or replace function app_org_id() returns uuid
language sql stable as
$$ select nullif(current_setting('app.org_id', true), '')::uuid $$;

create or replace function app_user_id() returns uuid
language sql stable as
$$ select nullif(current_setting('app.user_id', true), '')::uuid $$;

-- RLS sinov jadvali: qoida har tenant jadvalida shunday takrorlanadi.
create table tenant_ping (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null,
  note text not null
);
alter table tenant_ping enable row level security;
alter table tenant_ping force row level security;
create policy tenant_isolation on tenant_ping
  using (org_id = app_org_id()) with check (org_id = app_org_id());

grant usage on schema public to crm_app;
grant select, insert, update, delete on tenant_ping to crm_app;
