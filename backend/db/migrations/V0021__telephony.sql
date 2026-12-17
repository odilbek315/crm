-- IP telefoniya (1-bosqich): ATS webhooklari → qo'ng'iroqlar jurnali, mijoz/lidni raqam bo'yicha topish, avtomatik lid,
-- javobsiz qo'ng'iroq → vazifa, yozuv havolasi, operator (ichki raqam) bog'lash, statistika.

insert into permissions(code, description, scoped, owner_only) values
 ('calls.read', 'Qo''ng''iroqlar jurnalini ko''rish', true, false);
insert into role_permissions(role_id, permission, scope) values
 ('00000000-0000-0000-0000-0000000000a1', 'calls.read', 'org'),
 ('00000000-0000-0000-0000-0000000000a2', 'calls.read', 'org'),
 ('00000000-0000-0000-0000-0000000000a3', 'calls.read', 'team'),
 ('00000000-0000-0000-0000-0000000000a4', 'calls.read', 'own');

-- Raqam kaliti: faqat raqamlar, oxirgi 9 tasi (O'zbekiston: 998 + 9 raqam). "+998 90 123-45-67" = "901234567" = "0901234567".
create function phone_key(p text) returns text language sql immutable parallel safe as $$
  select nullif(right(regexp_replace(coalesce(p, ''), '\D', '', 'g'), 9), '')
$$;
create index customers_phone_key on customers(org_id, phone_key(phone)) where deleted_at is null and phone is not null;
create index leads_phone_key on leads(org_id, phone_key(phone)) where deleted_at is null and phone is not null;

-- Operatorlarning ichki raqamlari (ATS extension)
create table pbx_extensions (
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  ext text not null check (ext ~ '^[0-9A-Za-z*#+_-]{1,20}$'),
  primary key (org_id, user_id),
  unique (org_id, ext)
);
alter table pbx_extensions enable row level security; alter table pbx_extensions force row level security;
create policy tenant_isolation on pbx_extensions using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on pbx_extensions to current_user using (true) with check (true);
grant select, insert, update, delete on pbx_extensions to crm_app;

create table calls (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  external_id text not null check (length(external_id) between 1 and 200),
  direction text not null check (direction in ('in', 'out')),
  status text not null default 'ringing' check (status in ('ringing', 'answered', 'completed', 'missed', 'failed')),
  from_number text check (from_number is null or length(from_number) <= 40),
  to_number text check (to_number is null or length(to_number) <= 40),
  client_number text check (client_number is null or length(client_number) <= 40), -- tashqi tomon (mijoz) raqami
  ext text check (ext is null or length(ext) <= 20),
  user_id uuid references users(id),               -- operator (ext orqali)
  owner_user_id uuid references users(id),         -- ko'rinish doirasi uchun: operator, bo'lmasa mijoz/lid egasi
  team_id uuid references teams(id),
  customer_id uuid,
  lead_id uuid,
  started_at timestamptz not null default now(),
  answered_at timestamptz,
  ended_at timestamptz,
  duration_sec int check (duration_sec is null or duration_sec between 0 and 86400),
  talk_sec int check (talk_sec is null or talk_sec between 0 and 86400),
  recording_url text check (recording_url is null or (recording_url ~ '^https?://' and length(recording_url) <= 1000)),
  task_id uuid,
  activity_id uuid,
  lead_created boolean not null default false,
  updated_at timestamptz not null default now(),
  unique (org_id, external_id),
  foreign key (customer_id, org_id) references customers(id, org_id),
  foreign key (lead_id, org_id) references leads(id, org_id)
);
create index calls_org_started on calls(org_id, started_at desc);
create index calls_user_started on calls(org_id, user_id, started_at desc);
create index calls_client on calls(org_id, phone_key(client_number), started_at desc);
create index calls_active on calls(org_id, user_id) where status in ('ringing', 'answered');
alter table calls enable row level security; alter table calls force row level security;
create policy tenant_isolation on calls using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on calls to current_user using (true) with check (true);
grant select, insert, update on calls to crm_app;
