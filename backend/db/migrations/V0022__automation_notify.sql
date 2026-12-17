-- Avtomatlashtirish qoidalari (hodisa → shart → amal) va bildirishnoma kanallari (Telegram, SMS).

-- ---------- bildirishnomalar: yangi tur va Telegram yetkazish holati ----------
alter table notifications drop constraint notifications_kind_check;
alter table notifications add constraint notifications_kind_check check (kind in ('task_assigned', 'owner_assigned', 'automation'));
alter table notifications
  add column tg_sent_at timestamptz,
  add column tg_attempts int not null default 0,
  add column tg_claimed_at timestamptz;

-- Xodimning shaxsiy Telegram'i (korxona boti orqali bildirishnoma oladi)
create table user_telegram (
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  chat_id bigint not null,
  username text check (username is null or length(username) <= 100),
  linked_at timestamptz not null default now(),
  primary key (org_id, user_id),
  unique (org_id, chat_id)
);
alter table user_telegram enable row level security; alter table user_telegram force row level security;
create policy tenant_isolation on user_telegram using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on user_telegram to current_user using (true) with check (true);
grant select, insert, update, delete on user_telegram to crm_app;

create table telegram_link_codes (
  code text primary key check (code ~ '^[A-Za-z0-9_-]{16,64}$'),
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  expires_at timestamptz not null
);
alter table telegram_link_codes enable row level security; alter table telegram_link_codes force row level security;
create policy tenant_isolation on telegram_link_codes using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on telegram_link_codes to current_user using (true) with check (true);
grant select, insert, delete on telegram_link_codes to crm_app;

-- Fon jarayoni: Telegram'ga yuboriladigan bildirishnomalar (bot ulangan va xodim bog'langan korxonalar)
create function claim_notification_telegram(p_limit int)
returns table(id uuid, org_id uuid, owner_user_id uuid, chat_id bigint, kind text, entity text, entity_id uuid, title text, actor_name text)
language sql security definer set search_path = public, pg_temp as $$
  with picked as (
    select n.id from notifications n
      join user_telegram t on t.org_id = n.org_id and t.user_id = n.user_id
      join memberships m on m.org_id = n.org_id and m.user_id = n.user_id and m.status = 'active'
      join integrations i on i.org_id = n.org_id and i.provider = 'telegram_bot' and i.enabled
     where n.tg_sent_at is null and n.read_at is null and n.tg_attempts < 3 and n.created_at > now() - interval '1 day'
       and (n.tg_claimed_at is null or n.tg_claimed_at < now() - interval '5 minutes')
     order by n.created_at limit p_limit
     for update of n skip locked
  ), claimed as (
    update notifications n set tg_claimed_at = now(), tg_attempts = n.tg_attempts + 1 from picked p where n.id = p.id returning n.*
  )
  select c.id, c.org_id, (select m.user_id from memberships m where m.org_id = c.org_id and m.is_owner limit 1),
         t.chat_id, c.kind, c.entity, c.entity_id, c.title, a.name
    from claimed c join user_telegram t on t.org_id = c.org_id and t.user_id = c.user_id
    left join users a on a.id = c.actor_user_id
$$;
create function mark_notification_tg(p_id uuid) returns void language sql security definer set search_path = public, pg_temp as $$
  update notifications set tg_sent_at = now() where id = p_id
$$;
revoke all on function claim_notification_telegram(int), mark_notification_tg(uuid) from public;
grant execute on function claim_notification_telegram(int), mark_notification_tg(uuid) to crm_app;

-- ---------- avtomatlashtirish ----------
insert into permissions(code, description, scoped, owner_only) values
 ('automation.manage', 'Avtomatlashtirish qoidalarini boshqarish', false, false);
insert into role_permissions(role_id, permission, scope) values
 ('00000000-0000-0000-0000-0000000000a1', 'automation.manage', 'org'),
 ('00000000-0000-0000-0000-0000000000a2', 'automation.manage', 'org');

create table automation_rules (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  name text not null check (length(name) between 1 and 100),
  enabled boolean not null default true,
  trigger text not null check (trigger in ('lead.created', 'customer.created', 'deal.created', 'deal.stage_changed', 'deal.won', 'deal.lost', 'invoice.paid', 'call.missed')),
  conditions jsonb not null default '[]' check (jsonb_typeof(conditions) = 'array' and jsonb_array_length(conditions) <= 10),
  actions jsonb not null check (jsonb_typeof(actions) = 'array' and jsonb_array_length(actions) between 1 and 10),
  state jsonb not null default '{}',              -- masalan, navbat bilan taqsimlash ko'rsatkichi
  run_count int not null default 0,
  last_run_at timestamptz,
  created_by uuid not null references users(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
create index automation_rules_trigger on automation_rules(org_id, trigger) where enabled;
alter table automation_rules enable row level security; alter table automation_rules force row level security;
create policy tenant_isolation on automation_rules using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on automation_rules to current_user using (true) with check (true);
grant select, insert, update, delete on automation_rules to crm_app;

create table automation_events (
  id bigserial primary key,
  org_id uuid not null references organizations(id),
  event text not null,
  entity text not null,
  entity_id uuid not null,
  payload jsonb not null,
  created_at timestamptz not null default now(),
  claimed_at timestamptz,
  attempts int not null default 0,
  processed_at timestamptz
);
create index automation_events_pending on automation_events(id) where processed_at is null;
alter table automation_events enable row level security; alter table automation_events force row level security;
create policy tenant_isolation on automation_events using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on automation_events to current_user using (true) with check (true);
grant select on automation_events to crm_app;

create table automation_runs (
  id bigserial primary key,
  org_id uuid not null references organizations(id),
  rule_id uuid not null references automation_rules(id) on delete cascade,
  event_id bigint,
  entity text, entity_id uuid,
  status text not null check (status in ('ok', 'skipped', 'error')),
  message text check (message is null or length(message) <= 1000),
  created_at timestamptz not null default now()
);
create index automation_runs_rule on automation_runs(org_id, rule_id, id desc);
alter table automation_runs enable row level security; alter table automation_runs force row level security;
create policy tenant_isolation on automation_runs using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on automation_runs to current_user using (true) with check (true);
grant select, insert on automation_runs to crm_app;
grant usage on sequence automation_runs_id_seq to crm_app;

-- Hodisa navbatga faqat shu hodisaga yoqilgan qoida bo'lsa tushadi. Avtomatika o'zi qilgan o'zgarish (app.automation=1)
-- yangi hodisa tug'dirmaydi — qoidalar bir-birini cheksiz chaqirmaydi.
create function automation_enqueue(p_org uuid, p_event text, p_entity text, p_id uuid, p_payload jsonb) returns void
language plpgsql security definer set search_path = public, pg_temp as $$
begin
  if coalesce(current_setting('app.automation', true), '') = '1' then return; end if;
  if not exists (select 1 from automation_rules r where r.org_id = p_org and r.enabled and r.trigger = p_event) then return; end if;
  insert into automation_events(org_id, event, entity, entity_id, payload) values (p_org, p_event, p_entity, p_id, p_payload);
end $$;
revoke all on function automation_enqueue(uuid, text, text, uuid, jsonb) from public;

create function automation_events_trg() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
declare j jsonb := to_jsonb(NEW) - 'org_id' - 'row_version'; o jsonb := case when TG_OP = 'UPDATE' then to_jsonb(OLD) else '{}'::jsonb end;
        ent text := TG_TABLE_NAME;
begin
  if (j->>'deleted_at') is not null then return NEW; end if;
  if TG_OP = 'INSERT' then
    if ent = 'leads' then perform automation_enqueue(NEW.org_id, 'lead.created', ent, NEW.id, j);
    elsif ent = 'customers' then perform automation_enqueue(NEW.org_id, 'customer.created', ent, NEW.id, j);
    elsif ent = 'deals' then perform automation_enqueue(NEW.org_id, 'deal.created', ent, NEW.id, j);
    end if;
    return NEW;
  end if;
  if ent = 'deals' then
    if o->>'outcome' is distinct from j->>'outcome' and j->>'outcome' in ('won', 'lost') then
      perform automation_enqueue(NEW.org_id, 'deal.' || (j->>'outcome'), ent, NEW.id, j);
    end if;
    if o->>'stage_id' is distinct from j->>'stage_id' then
      perform automation_enqueue(NEW.org_id, 'deal.stage_changed', ent, NEW.id, j || jsonb_build_object('previous_stage_id', o->'stage_id'));
    end if;
  elsif ent = 'invoices' and o->>'status' is distinct from j->>'status' and j->>'status' = 'Paid' then
    perform automation_enqueue(NEW.org_id, 'invoice.paid', ent, NEW.id, j);
  elsif ent = 'calls' and o->>'status' is distinct from j->>'status' and j->>'status' = 'missed' then
    perform automation_enqueue(NEW.org_id, 'call.missed', ent, NEW.id, j);
  end if;
  return NEW;
end $$;
create trigger automation_leads     after insert or update on leads     for each row execute function automation_events_trg();
create trigger automation_customers after insert or update on customers for each row execute function automation_events_trg();
create trigger automation_deals     after insert or update on deals     for each row execute function automation_events_trg();
create trigger automation_invoices  after update on invoices for each row execute function automation_events_trg();
create trigger automation_calls     after update on calls for each row execute function automation_events_trg();

create function claim_automation_events(p_limit int)
returns table(id bigint, org_id uuid, event text, entity text, entity_id uuid, payload jsonb)
language sql security definer set search_path = public, pg_temp as $$
  with picked as (
    select e.id from automation_events e
     where e.processed_at is null and e.attempts < 3 and (e.claimed_at is null or e.claimed_at < now() - interval '5 minutes')
     order by e.id limit p_limit for update skip locked
  )
  update automation_events e set claimed_at = now(), attempts = e.attempts + 1 from picked p where e.id = p.id
  returning e.id, e.org_id, e.event, e.entity, e.entity_id, e.payload
$$;
create function finish_automation_event(p_id bigint) returns void language sql security definer set search_path = public, pg_temp as $$
  update automation_events set processed_at = now() where id = p_id
$$;
revoke all on function claim_automation_events(int), finish_automation_event(bigint) from public;
grant execute on function claim_automation_events(int), finish_automation_event(bigint) to crm_app;

-- Qoida amali: xodimga ichki bildirishnoma (email va Telegram navbatlari ham shu yerdan oladi)
create function automation_notify(p_user uuid, p_title text, p_entity text, p_entity_id uuid) returns void
language sql security definer set search_path = public, pg_temp as $$
  insert into notifications(org_id, user_id, kind, entity, entity_id, title)
  select app_org_id(), p_user, 'automation', p_entity, p_entity_id, left(p_title, 300)
   where app_org_id() is not null
     and exists (select 1 from memberships m where m.org_id = app_org_id() and m.user_id = p_user and m.status = 'active')
$$;
revoke all on function automation_notify(uuid, text, text, uuid) from public;
grant execute on function automation_notify(uuid, text, text, uuid) to crm_app;
