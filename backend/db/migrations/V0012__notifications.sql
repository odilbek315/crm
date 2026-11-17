-- Bildirishnomalar: faqat egasi ko'radi (RLS: org + user). Yozuvni DB trigger (definer) qo'shadi — ilova o'zi yarata olmaydi.

create table notifications (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  kind text not null check (kind in ('task_assigned','owner_assigned')),
  entity text not null,
  entity_id uuid not null,
  title text,
  actor_user_id uuid references users(id),
  created_at timestamptz not null default now(),
  read_at timestamptz
);
create index notifications_user on notifications(org_id, user_id, created_at desc);
create index notifications_unread on notifications(org_id, user_id) where read_at is null;
alter table notifications enable row level security; alter table notifications force row level security;
create policy own_rows on notifications
  using (org_id = app_org_id() and user_id = nullif(current_setting('app.user_id', true), '')::uuid)
  with check (org_id = app_org_id() and user_id = nullif(current_setting('app.user_id', true), '')::uuid);
-- Ilova o'qiy oladi va faqat "o'qilgan" belgisini qo'ya oladi; yaratish/o'chirish yo'q.
grant select on notifications to crm_app;
grant update (read_at) on notifications to crm_app;

create function notify_assignment() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
declare
  actor uuid := nullif(current_setting('app.user_id', true), '')::uuid;
  j jsonb := to_jsonb(NEW);
  o jsonb := case when TG_OP = 'UPDATE' then to_jsonb(OLD) else '{}'::jsonb end;
  target uuid; k text;
begin
  if TG_TABLE_NAME = 'tasks' then
    k := 'task_assigned';
    target := nullif(j->>'assignee_user_id', '')::uuid;
    if TG_OP = 'UPDATE' and o->>'assignee_user_id' is not distinct from j->>'assignee_user_id' then return NEW; end if;
  else
    k := 'owner_assigned';
    target := nullif(j->>'owner_user_id', '')::uuid;
    if TG_OP = 'UPDATE' and o->>'owner_user_id' is not distinct from j->>'owner_user_id' then return NEW; end if;
  end if;
  if target is null or target is not distinct from actor then return NEW; end if;
  -- Faqat shu korxona a'zosiga
  if not exists (select 1 from memberships m where m.org_id = NEW.org_id and m.user_id = target) then return NEW; end if;
  insert into notifications(org_id, user_id, kind, entity, entity_id, title, actor_user_id)
  values (NEW.org_id, target, k, TG_TABLE_NAME, NEW.id, coalesce(j->>'title', j->>'name'), actor);
  return NEW;
end $$;

create trigger notify_tasks     after insert or update on tasks     for each row execute function notify_assignment();
create trigger notify_deals     after insert or update on deals     for each row execute function notify_assignment();
create trigger notify_leads     after insert or update on leads     for each row execute function notify_assignment();
create trigger notify_customers after insert or update on customers for each row execute function notify_assignment();
