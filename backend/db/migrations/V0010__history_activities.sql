-- O'zgarishlar tarixi (maydon darajasida, bazadagi trigger orqali — chetlab o'tib bo'lmaydi) va Faoliyat lentasi.

create table record_changes (
  id bigint generated always as identity primary key,
  org_id uuid not null references organizations(id),
  entity text not null,
  entity_id uuid not null,
  action text not null check (action in ('create','update','delete','restore')),
  actor_user_id uuid references users(id),
  changes jsonb,
  at timestamptz not null default now()
);
create index record_changes_entity on record_changes(org_id, entity, entity_id, at desc);
alter table record_changes enable row level security; alter table record_changes force row level security;
create policy tenant_isolation on record_changes using (org_id = app_org_id()) with check (org_id = app_org_id());
-- Ilova faqat o'qiy oladi; yozuvni faqat trigger (definer) qo'shadi, o'zgartirib/o'chirib bo'lmaydi.
grant select on record_changes to crm_app;

create function track_changes() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
declare
  o jsonb; n jsonb; diff jsonb := '{}'::jsonb; k text; act text;
  skip text[] := array['id','org_id','created_at','updated_at','row_version','deleted_at','owner_user_id',
                       'stage_id','pipeline_id','stage','outcome','closed_at','lost_reason_id','lost_note'];
  actor uuid := nullif(current_setting('app.user_id', true), '')::uuid;
begin
  if TG_OP = 'INSERT' then
    insert into record_changes(org_id, entity, entity_id, action, actor_user_id) values (NEW.org_id, TG_TABLE_NAME, NEW.id, 'create', actor);
    return NEW;
  end if;
  o := to_jsonb(OLD); n := to_jsonb(NEW);
  if o->'deleted_at' = 'null'::jsonb and n->'deleted_at' <> 'null'::jsonb then act := 'delete';
  elsif o->'deleted_at' <> 'null'::jsonb and n->'deleted_at' = 'null'::jsonb then act := 'restore';
  else act := 'update'; end if;
  for k in select jsonb_object_keys(n) loop
    if k = any(skip) then continue; end if;
    if o->k is distinct from n->k then
      diff := diff || jsonb_build_object(k, jsonb_build_object('old', o->k, 'new', n->k));
    end if;
  end loop;
  -- Egasi o'zgarishi ham muhim
  if o->'owner_user_id' is distinct from n->'owner_user_id' then
    diff := diff || jsonb_build_object('owner_user_id', jsonb_build_object('old', o->'owner_user_id', 'new', n->'owner_user_id'));
  end if;
  if act <> 'update' or diff <> '{}'::jsonb then
    insert into record_changes(org_id, entity, entity_id, action, actor_user_id, changes)
    values (NEW.org_id, TG_TABLE_NAME, NEW.id, act, actor, nullif(diff, '{}'::jsonb));
  end if;
  return NEW;
end $$;

create trigger track_customers after insert or update on customers for each row execute function track_changes();
create trigger track_leads     after insert or update on leads     for each row execute function track_changes();
create trigger track_deals     after insert or update on deals     for each row execute function track_changes();
create trigger track_tasks     after insert or update on tasks     for each row execute function track_changes();
create trigger track_products  after insert or update on products  for each row execute function track_changes();
create trigger track_invoices  after insert or update on invoices  for each row execute function track_changes();
create trigger track_employees after insert or update on employees for each row execute function track_changes();
create trigger track_documents after insert or update on documents for each row execute function track_changes();

-- Faoliyat lentasi: qo'ng'iroq, uchrashuv, xat, izoh. Ko'rinish ruxsati ota yozuvdan (mijoz/lid/bitim) olinadi.
create table activities (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  entity text not null check (entity in ('customers','leads','deals')),
  entity_id uuid not null,
  kind text not null check (kind in ('note','call','meeting','email')),
  title text check (title is null or length(title) <= 200),
  body text check (body is null or length(body) <= 5000),
  occurred_at timestamptz not null default now(),
  author_user_id uuid references users(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  edited boolean not null default false,
  deleted_at timestamptz,
  check (title is not null or body is not null),
  unique (id, org_id)
);
create index activities_entity on activities(org_id, entity, entity_id, occurred_at desc) where deleted_at is null;
alter table activities enable row level security; alter table activities force row level security;
create policy tenant_isolation on activities using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on activities to crm_app;

-- Izoh tahriri: eski matn saqlanadi (versiyalash)
create table activity_versions (
  id bigint generated always as identity primary key,
  org_id uuid not null references organizations(id),
  activity_id uuid not null,
  title text, body text,
  edited_by uuid references users(id),
  at timestamptz not null default now(),
  foreign key (activity_id, org_id) references activities(id, org_id)
);
alter table activity_versions enable row level security; alter table activity_versions force row level security;
create policy tenant_isolation on activity_versions using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select on activity_versions to crm_app;

create function activities_version() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
begin
  if OLD.title is distinct from NEW.title or OLD.body is distinct from NEW.body then
    insert into activity_versions(org_id, activity_id, title, body, edited_by, at)
    values (OLD.org_id, OLD.id, OLD.title, OLD.body, nullif(current_setting('app.user_id', true), '')::uuid, now());
    NEW.edited := true; NEW.updated_at := now();
  end if;
  return NEW;
end $$;
create trigger activities_version_trg before update on activities for each row execute function activities_version();
