-- Ruxsatlar katalogi, rollar, jamoa daraxti, o'zgarmas audit

create table permissions (
  code text primary key,
  description text not null,
  scoped boolean not null,          -- own/team/org ko'lami qo'llanadimi
  owner_only boolean not null default false
);

insert into permissions(code, description, scoped, owner_only) values
 ('customers.read','Mijozlarni ko''rish',true,false),('customers.write','Mijoz yaratish/tahrirlash',true,false),('customers.delete','Mijozni o''chirish',true,false),
 ('leads.read','Lidlarni ko''rish',true,false),('leads.write','Lid yaratish/tahrirlash',true,false),('leads.delete','Lidni o''chirish',true,false),
 ('deals.read','Bitimlarni ko''rish',true,false),('deals.write','Bitim yaratish/tahrirlash',true,false),('deals.delete','Bitimni o''chirish',true,false),
 ('tasks.read','Vazifalarni ko''rish',true,false),('tasks.write','Vazifa yaratish/tahrirlash',true,false),('tasks.delete','Vazifani o''chirish',true,false),
 ('invoices.read','Hisob-fakturalarni ko''rish',true,false),('invoices.write','Hisob-faktura yaratish/tahrirlash',true,false),('invoices.delete','Hisob-fakturani o''chirish',true,false),
 ('documents.read','Hujjatlarni ko''rish',true,false),('documents.write','Hujjat yuklash/tahrirlash',true,false),('documents.delete','Hujjatni o''chirish',true,false),
 ('approvals.read','Tasdiqlashlarni ko''rish',true,false),('approvals.decide','Tasdiqlash/rad etish',true,false),
 ('analytics.read','Analitikani ko''rish',true,false),
 ('products.read','Mahsulotlarni ko''rish',false,false),('products.write','Mahsulot yaratish/tahrirlash',false,false),('products.delete','Mahsulotni o''chirish',false,false),
 ('employees.read','Xodimlarni ko''rish',false,false),('employees.write','Xodim yaratish/tahrirlash',false,false),('employees.delete','Xodimni o''chirish',false,false),
 ('chat.use','Chatdan foydalanish',false,false),('chat.manage','Chat guruhlarini boshqarish',false,false),
 ('audit.read','Audit jurnalini ko''rish',false,false),
 ('members.read','A''zolarni ko''rish',false,false),('members.invite','Taklif yuborish',false,false),('members.manage','A''zo rolini o''zgartirish/olib tashlash',false,false),
 ('roles.manage','Rollarni boshqarish',false,false),('teams.manage','Jamoalarni boshqarish',false,false),
 ('org.settings','Korxona sozlamalari',false,false),
 ('org.billing','Obuna va to''lov',false,true),('org.transfer','Ownerlikni topshirish',false,true);

create table roles (
  id uuid primary key default gen_random_uuid(),
  org_id uuid references organizations(id),
  key text,                          -- faqat tizim rollari uchun
  name text not null,
  is_system boolean not null default false,
  created_at timestamptz not null default now(),
  check ((org_id is null) = is_system),
  check (is_system = (key is not null))
);
create unique index roles_name_unique on roles (coalesce(org_id, '00000000-0000-0000-0000-000000000000'::uuid), lower(name));

create table role_permissions (
  role_id uuid not null references roles(id) on delete cascade,
  permission text not null references permissions(code),
  scope text not null check (scope in ('own','team','org')),
  primary key (role_id, permission)
);

-- Tizim rollari (hammada bir xil, o'zgarmas): qat'iy identifikatorlar
insert into roles(id, key, name, is_system) values
 ('00000000-0000-0000-0000-0000000000a1','owner','Owner',true),
 ('00000000-0000-0000-0000-0000000000a2','admin','Admin',true),
 ('00000000-0000-0000-0000-0000000000a3','manager','Manager',true),
 ('00000000-0000-0000-0000-0000000000a4','sales','Sotuvchi',true),
 ('00000000-0000-0000-0000-0000000000a5','accountant','Buxgalter',true),
 ('00000000-0000-0000-0000-0000000000a6','viewer','Kuzatuvchi',true);

insert into role_permissions select '00000000-0000-0000-0000-0000000000a1', code, 'org' from permissions;
insert into role_permissions select '00000000-0000-0000-0000-0000000000a2', code, 'org' from permissions where not owner_only;

insert into role_permissions(role_id, permission, scope)
select '00000000-0000-0000-0000-0000000000a3', c, 'team' from unnest(array[
 'customers.read','customers.write','leads.read','leads.write','deals.read','deals.write','tasks.read','tasks.write','tasks.delete',
 'invoices.read','invoices.write','documents.read','documents.write','approvals.read','approvals.decide','analytics.read']) c;
insert into role_permissions(role_id, permission, scope)
select '00000000-0000-0000-0000-0000000000a3', c, 'org' from unnest(array['products.read','employees.read','chat.use','members.read']) c;

insert into role_permissions(role_id, permission, scope)
select '00000000-0000-0000-0000-0000000000a4', c, 'own' from unnest(array[
 'customers.read','customers.write','leads.read','leads.write','deals.read','deals.write','tasks.read','tasks.write','tasks.delete',
 'documents.read','documents.write','invoices.read','analytics.read']) c;
insert into role_permissions(role_id, permission, scope)
select '00000000-0000-0000-0000-0000000000a4', c, 'org' from unnest(array['products.read','chat.use','members.read']) c;

insert into role_permissions(role_id, permission, scope)
select '00000000-0000-0000-0000-0000000000a5', c, 'org' from unnest(array[
 'invoices.read','invoices.write','invoices.delete','customers.read','deals.read','documents.read','approvals.read','analytics.read',
 'products.read','products.write','chat.use','members.read']) c;

insert into role_permissions(role_id, permission, scope)
select '00000000-0000-0000-0000-0000000000a6', c, 'org' from unnest(array[
 'customers.read','leads.read','deals.read','tasks.read','invoices.read','documents.read','approvals.read','analytics.read',
 'products.read','chat.use','members.read']) c;

create table teams (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  parent_id uuid references teams(id),
  name text not null,
  kind text not null check (kind in ('branch','department','group')),
  path ltree not null,
  created_at timestamptz not null default now()
);
create index teams_path on teams using gist(path);
create index teams_org on teams(org_id);

-- a'zolik: role_key o'rniga role_id, jamoa
alter table memberships add column role_id uuid references roles(id), add column team_id uuid references teams(id);
update memberships m set role_id = (select id from roles r where r.is_system and r.key = m.role_key);
alter table memberships alter column role_id set not null;
alter table memberships drop column role_key;
alter table memberships add constraint memberships_owner_role check (is_owner = (role_id = '00000000-0000-0000-0000-0000000000a1'));

alter table invites add column role_id uuid references roles(id), add column team_id uuid references teams(id);
update invites i set role_id = (select id from roles r where r.is_system and r.key = i.role_key);
alter table invites alter column role_id set not null;
alter table invites drop column role_key;
alter table invites add constraint invites_not_owner check (role_id <> '00000000-0000-0000-0000-0000000000a1');

-- RLS
alter table roles enable row level security;       alter table roles force row level security;
alter table role_permissions enable row level security; alter table role_permissions force row level security;
alter table teams enable row level security;       alter table teams force row level security;

create policy r_select on roles for select using (org_id is null or org_id = app_org_id());
create policy r_insert on roles for insert with check (org_id = app_org_id() and not is_system);
create policy r_update on roles for update using (org_id = app_org_id()) with check (org_id = app_org_id() and not is_system);
create policy r_delete on roles for delete using (org_id = app_org_id());

create policy rp_select on role_permissions for select using (exists (select 1 from roles r where r.id = role_id and (r.org_id is null or r.org_id = app_org_id())));
create policy rp_insert on role_permissions for insert with check (exists (select 1 from roles r where r.id = role_id and r.org_id = app_org_id()));
create policy rp_update on role_permissions for update using (exists (select 1 from roles r where r.id = role_id and r.org_id = app_org_id()))
  with check (exists (select 1 from roles r where r.id = role_id and r.org_id = app_org_id()));
create policy rp_delete on role_permissions for delete using (exists (select 1 from roles r where r.id = role_id and r.org_id = app_org_id()));

create policy t_all on teams using (org_id = app_org_id()) with check (org_id = app_org_id());

-- Audit: faqat qo'shish, hash zanjiri bilan
create table audit_log (
  id bigserial primary key,
  org_id uuid not null references organizations(id),
  actor_user_id uuid,
  action text not null,
  entity_type text,
  entity_id text,
  data jsonb not null default '{}',
  ip text,
  at timestamptz not null,
  prev_hash bytea,
  hash bytea not null
);
create index audit_org_id on audit_log(org_id, id);
alter table audit_log enable row level security;
alter table audit_log force row level security;
create policy a_select on audit_log for select using (org_id = app_org_id());
create policy a_insert on audit_log for insert with check (org_id = app_org_id());

create function audit_immutable() returns trigger language plpgsql as
$$ begin raise exception 'audit_log faqat qo''shish uchun'; end $$;
create trigger audit_no_change before update or delete on audit_log for each row execute function audit_immutable();
create trigger audit_no_truncate before truncate on audit_log for each statement execute function audit_immutable();

create function audit_payload(p_id bigint, p_org uuid, p_actor uuid, p_action text, p_et text, p_eid text, p_data jsonb, p_ip text, p_at timestamptz)
returns bytea language sql immutable as
$$ select convert_to(concat_ws('|', p_id, p_org, coalesce(p_actor::text,''), p_action, coalesce(p_et,''), coalesce(p_eid,''),
   p_data::text, coalesce(p_ip,''), to_char(p_at at time zone 'UTC','YYYY-MM-DD"T"HH24:MI:SS.US')), 'UTF8') $$;

create function audit_append(p_action text, p_entity_type text, p_entity_id text, p_data jsonb, p_ip text)
returns bigint language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_prev bytea; v_id bigint; v_at timestamptz := clock_timestamp(); v_data jsonb := coalesce(p_data, '{}'::jsonb);
begin
  if v_org is null then raise exception 'audit_append: korxona konteksti kerak'; end if;
  perform pg_advisory_xact_lock(hashtextextended(v_org::text, 7));
  select hash into v_prev from audit_log where org_id = v_org order by id desc limit 1;
  v_id := nextval(pg_get_serial_sequence('audit_log', 'id'));
  insert into audit_log(id, org_id, actor_user_id, action, entity_type, entity_id, data, ip, at, prev_hash, hash)
  values (v_id, v_org, app_user_id(), p_action, p_entity_type, p_entity_id, v_data, p_ip, v_at, v_prev,
    digest(coalesce(v_prev, ''::bytea) || audit_payload(v_id, v_org, app_user_id(), p_action, p_entity_type, p_entity_id, v_data, p_ip, v_at), 'sha256'));
  return v_id;
end $$;

-- Zanjirni tekshiradi: birinchi buzilgan yozuv id'sini qaytaradi (butun bo'lsa null)
create function audit_verify() returns bigint language plpgsql security definer set search_path = public, pg_temp as
$$
declare r record; v_prev bytea := null;
begin
  for r in select * from audit_log where org_id = app_org_id() order by id loop
    if r.prev_hash is distinct from v_prev then return r.id; end if;
    if r.hash <> digest(coalesce(v_prev, ''::bytea) || audit_payload(r.id, r.org_id, r.actor_user_id, r.action, r.entity_type, r.entity_id, r.data, r.ip, r.at), 'sha256') then return r.id; end if;
    v_prev := r.hash;
  end loop;
  return null;
end $$;

grant select on permissions to crm_app;
grant select, insert, update, delete on roles, role_permissions, teams to crm_app;
grant select on audit_log to crm_app;   -- yozish faqat audit_append() orqali
grant execute on function audit_append(text,text,text,jsonb,text), audit_verify() to crm_app;
