-- Savdo varonkalari (bir nechta), bosqichlar, yo'qotish sabablari.
-- Bitimning bosqichi endi pipeline_stages ga bog'lanadi; `stage` matni va `outcome` bazadagi trigger orqali sinxron saqlanadi.

create table pipelines (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  name text not null check (length(name) between 1 and 100),
  is_default boolean not null default false,
  position int not null default 0,
  archived_at timestamptz,
  created_at timestamptz not null default now(),
  unique (id, org_id)
);
create unique index pipelines_one_default on pipelines(org_id) where is_default and archived_at is null;
create unique index pipelines_name_unique on pipelines(org_id, lower(name)) where archived_at is null;

create table pipeline_stages (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  pipeline_id uuid not null,
  name text not null check (length(name) between 1 and 100),
  position int not null default 0,
  probability int not null default 0 check (probability between 0 and 100),
  kind text not null default 'open' check (kind in ('open','won','lost')),
  color text not null default '#64748b' check (color ~ '^#[0-9a-fA-F]{6}$'),
  created_at timestamptz not null default now(),
  unique (id, org_id),
  foreign key (pipeline_id, org_id) references pipelines(id, org_id)
);
create index pipeline_stages_pipeline on pipeline_stages(pipeline_id, position);
create unique index pipeline_stages_name_unique on pipeline_stages(pipeline_id, lower(name));

create table loss_reasons (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  name text not null check (length(name) between 1 and 100),
  position int not null default 0,
  archived_at timestamptz,
  created_at timestamptz not null default now(),
  unique (id, org_id)
);
create unique index loss_reasons_name_unique on loss_reasons(org_id, lower(name)) where archived_at is null;

alter table pipelines enable row level security; alter table pipelines force row level security;
alter table pipeline_stages enable row level security; alter table pipeline_stages force row level security;
alter table loss_reasons enable row level security; alter table loss_reasons force row level security;
create policy tenant_isolation on pipelines using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy tenant_isolation on pipeline_stages using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy tenant_isolation on loss_reasons using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update, delete on pipelines, pipeline_stages, loss_reasons to crm_app;

-- Bitimga yangi ustunlar
alter table deals
  add column pipeline_id uuid,
  add column stage_id uuid,
  add column outcome text not null default 'open' check (outcome in ('open','won','lost')),
  add column lost_reason_id uuid,
  add column lost_note text check (lost_note is null or length(lost_note) <= 1000),
  add column closed_at timestamptz,
  add foreign key (pipeline_id, org_id) references pipelines(id, org_id),
  add foreign key (stage_id, org_id) references pipeline_stages(id, org_id),
  add foreign key (lost_reason_id, org_id) references loss_reasons(id, org_id);
create index deals_pipeline_stage on deals(org_id, pipeline_id, stage_id) where deleted_at is null;
create index deals_outcome on deals(org_id, outcome, closed_at) where deleted_at is null;

alter table deal_stage_history
  add column from_stage_id uuid,
  add column to_stage_id uuid,
  add column lost_reason_id uuid;

-- Korxonaga standart varonka va yo'qotish sabablarini yaratadi (bo'lmasa). Chaqiruvchi ruxsati (RLS) bilan ishlaydi.
create function seed_sales_defaults(p_org uuid) returns void language plpgsql as $$
declare pid uuid;
begin
  if p_org is distinct from app_org_id() then raise exception 'Korxona mos emas'; end if;
  if not exists (select 1 from pipelines where org_id = p_org) then
    pid := gen_random_uuid();
    insert into pipelines(id, org_id, name, is_default, position) values (pid, p_org, 'Asosiy varonka', true, 0);
    insert into pipeline_stages(org_id, pipeline_id, name, position, probability, kind, color) values
      (p_org, pid, 'Dastlabki aloqa',    0, 10,  'open', '#64748b'),
      (p_org, pid, 'Ehtiyojni aniqlash', 1, 25,  'open', '#0ea5e9'),
      (p_org, pid, 'Taklif yuborildi',   2, 50,  'open', '#8b5cf6'),
      (p_org, pid, 'Muzokara',           3, 75,  'open', '#f59e0b'),
      (p_org, pid, 'Yutildi',            4, 100, 'won',  '#10b981'),
      (p_org, pid, 'Yo''qotildi',        5, 0,   'lost', '#ef4444');
  end if;
  if not exists (select 1 from loss_reasons where org_id = p_org) then
    insert into loss_reasons(org_id, name, position) values
      (p_org, 'Narx qimmat', 0), (p_org, 'Raqobatchini tanladi', 1), (p_org, 'Byudjet yo''q', 2),
      (p_org, 'Javob bermadi', 3), (p_org, 'Ehtiyoj yo''qoldi', 4), (p_org, 'Boshqa', 5);
  end if;
end $$;
grant execute on function seed_sales_defaults(uuid) to crm_app;

-- Mavjud korxonalar: standart varonka + eski bosqich nomlarini yangisiga ko'chirish
do $$
declare o record; pid uuid;
begin
  for o in select id from organizations loop
    perform set_config('app.org_id', o.id::text, true);
    perform seed_sales_defaults(o.id);
    select id into pid from pipelines where org_id = o.id and is_default;
    update deals d set pipeline_id = pid,
      stage_id = (select s.id from pipeline_stages s where s.pipeline_id = pid and s.name = case d.stage
        when 'Prospecting' then 'Dastlabki aloqa' when 'Qualification' then 'Ehtiyojni aniqlash'
        when 'Proposal' then 'Taklif yuborildi' when 'Negotiation' then 'Muzokara'
        when 'Closed Won' then 'Yutildi' when 'Closed Lost' then 'Yo''qotildi' else 'Dastlabki aloqa' end)
      where d.org_id = o.id;
    update deals d set stage = s.name, outcome = s.kind,
      closed_at = case when s.kind <> 'open' then d.updated_at end
      from pipeline_stages s where s.id = d.stage_id and s.org_id = d.org_id and d.org_id = o.id;
    update deal_stage_history h set
      from_stage_id = (select s.id from pipeline_stages s where s.pipeline_id = pid and s.name = case h.from_stage
        when 'Prospecting' then 'Dastlabki aloqa' when 'Qualification' then 'Ehtiyojni aniqlash'
        when 'Proposal' then 'Taklif yuborildi' when 'Negotiation' then 'Muzokara'
        when 'Closed Won' then 'Yutildi' when 'Closed Lost' then 'Yo''qotildi' end),
      to_stage_id = (select s.id from pipeline_stages s where s.pipeline_id = pid and s.name = case h.to_stage
        when 'Prospecting' then 'Dastlabki aloqa' when 'Qualification' then 'Ehtiyojni aniqlash'
        when 'Proposal' then 'Taklif yuborildi' when 'Negotiation' then 'Muzokara'
        when 'Closed Won' then 'Yutildi' when 'Closed Lost' then 'Yo''qotildi' end)
      where h.org_id = o.id;
    update deal_stage_history set from_stage = (select name from pipeline_stages where id = from_stage_id),
                                  to_stage = coalesce((select name from pipeline_stages where id = to_stage_id), to_stage)
      where org_id = o.id and (from_stage_id is not null or to_stage_id is not null);
    -- Tarixi yo'q bitimlarga boshlang'ich yozuv
    insert into deal_stage_history(org_id, deal_id, from_stage, to_stage, to_stage_id, changed_by, changed_at)
      select d.org_id, d.id, null, d.stage, d.stage_id, d.owner_user_id, d.created_at from deals d
      where d.org_id = o.id and not exists (select 1 from deal_stage_history h where h.deal_id = d.id);
  end loop;
end $$;

-- Bitim bosqichi sinxronizatsiyasi (invariantlar bazada)
create function deals_sync_stage() returns trigger language plpgsql as $$
declare s record; stage_changed boolean;
begin
  stage_changed := TG_OP = 'INSERT' or NEW.stage_id is distinct from OLD.stage_id;
  if NEW.stage_id is null then
    -- Yangi korxonada hali varonka yo'q bo'lsa, standartini yaratamiz
    if not exists (select 1 from pipelines where org_id = NEW.org_id) then perform seed_sales_defaults(NEW.org_id); end if;
    select st.id, st.pipeline_id, st.name, st.kind into s
      from pipeline_stages st join pipelines p on p.id = st.pipeline_id and p.org_id = st.org_id
     where st.org_id = NEW.org_id and p.archived_at is null and st.kind = 'open'
       and ((NEW.pipeline_id is not null and p.id = NEW.pipeline_id) or (NEW.pipeline_id is null and p.is_default))
     order by st.position limit 1;
    if not found then raise exception 'Varonka yoki uning boshlang''ich bosqichi topilmadi'; end if;
    NEW.stage_id := s.id; stage_changed := true;
  else
    select st.id, st.pipeline_id, st.name, st.kind into s from pipeline_stages st where st.id = NEW.stage_id and st.org_id = NEW.org_id;
    if not found then raise exception 'Bosqich topilmadi'; end if;
    if TG_OP = 'INSERT' and NEW.pipeline_id is not null and NEW.pipeline_id <> s.pipeline_id then
      raise exception 'Bosqich tanlangan varonkaga tegishli emas';
    end if;
  end if;
  if stage_changed and exists (select 1 from pipelines where id = s.pipeline_id and org_id = NEW.org_id and archived_at is not null) then
    raise exception 'Arxivlangan varonkaga bitim qo''yib bo''lmaydi';
  end if;
  NEW.pipeline_id := s.pipeline_id; NEW.stage := s.name; NEW.outcome := s.kind;
  if s.kind = 'lost' then
    if NEW.lost_reason_id is null then raise exception 'Yo''qotish sababini ko''rsating'; end if;
  else
    NEW.lost_reason_id := null; NEW.lost_note := null;
  end if;
  if s.kind = 'open' then NEW.closed_at := null;
  elsif stage_changed then NEW.closed_at := now();
  end if;
  return NEW;
end $$;
create trigger deals_sync_stage_trg before insert or update of stage_id, pipeline_id, lost_reason_id on deals
  for each row execute function deals_sync_stage();

-- Bitim yaratilganda boshlang'ich tarix yozuvi
create function deals_initial_history() returns trigger language plpgsql as $$
begin
  insert into deal_stage_history(org_id, deal_id, from_stage, to_stage, to_stage_id, changed_by)
  values (NEW.org_id, NEW.id, null, NEW.stage, NEW.stage_id, NEW.owner_user_id);
  return NEW;
end $$;
create trigger deals_initial_history_trg after insert on deals for each row execute function deals_initial_history();

-- Eski matnli bosqich endi trigger orqali to'ladi
alter table deals alter column stage drop default;

-- Ruxsat: varonkalarni boshqarish (faqat Owner va Admin)
insert into permissions(code, description, scoped, owner_only) values ('pipelines.manage','Savdo varonkalari va yo''qotish sabablarini boshqarish',false,false);
insert into role_permissions(role_id, permission, scope) values
 ('00000000-0000-0000-0000-0000000000a1','pipelines.manage','org'),
 ('00000000-0000-0000-0000-0000000000a2','pipelines.manage','org');
