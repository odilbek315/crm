-- AI yordamchi (chat): suhbatlar foydalanuvchining shaxsiy yozuvi (korxona ichida ham boshqalar ko'rmaydi).
-- Yozuvchi amallar (vazifa yaratish, bosqich o'zgartirish ...) avval "pending" bo'lib saqlanadi va faqat
-- foydalanuvchi tasdiqlagandan keyin, uning o'sha paytdagi huquqi bilan bajariladi.

create table ai_conversations (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  title text not null default '' check (length(title) <= 200),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
create index ai_conversations_user on ai_conversations(org_id, user_id, updated_at desc);

create table ai_messages (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  conversation_id uuid not null references ai_conversations(id) on delete cascade,
  role text not null check (role in ('user', 'assistant')),
  text text not null check (length(text) <= 20000),
  provider text,
  created_at timestamptz not null default clock_timestamp()
);
create index ai_messages_conv on ai_messages(conversation_id, created_at);

create table ai_actions (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  conversation_id uuid not null references ai_conversations(id) on delete cascade,
  message_id uuid not null references ai_messages(id) on delete cascade,
  tool text not null check (length(tool) <= 60),
  args jsonb not null,
  summary text not null check (length(summary) <= 2000),
  status text not null default 'pending' check (status in ('pending', 'running', 'done', 'canceled', 'failed', 'expired')),
  result text check (length(result) <= 2000),
  link text check (length(link) <= 300),
  created_at timestamptz not null default now(),
  decided_at timestamptz
);
create index ai_actions_message on ai_actions(message_id);

alter table ai_conversations enable row level security; alter table ai_conversations force row level security;
create policy own_rows on ai_conversations
  using (org_id = app_org_id() and user_id = app_user_id())
  with check (org_id = app_org_id() and user_id = app_user_id());
alter table ai_messages enable row level security; alter table ai_messages force row level security;
create policy own_rows on ai_messages
  using (org_id = app_org_id() and user_id = app_user_id())
  with check (org_id = app_org_id() and user_id = app_user_id());
alter table ai_actions enable row level security; alter table ai_actions force row level security;
create policy own_rows on ai_actions
  using (org_id = app_org_id() and user_id = app_user_id())
  with check (org_id = app_org_id() and user_id = app_user_id());

grant select, insert, update (title, updated_at), delete on ai_conversations to crm_app;
grant select, insert on ai_messages to crm_app;
grant select, insert, update (status, result, link, decided_at) on ai_actions to crm_app;

-- Hisobini o'chirgan foydalanuvchining AI suhbatlari ham o'chadi (users qatori anonimlashtirilib qoladi)
create function ai_purge_deleted_user() returns trigger language plpgsql security definer set search_path = pg_catalog, public as $$
begin
  if NEW.status = 'deleted' and OLD.status is distinct from 'deleted' then
    delete from ai_actions where user_id = NEW.id;
    delete from ai_messages where user_id = NEW.id;
    delete from ai_conversations where user_id = NEW.id;
  end if;
  return NEW;
end $$;
create trigger users_ai_purge after update of status on users for each row execute function ai_purge_deleted_user();
