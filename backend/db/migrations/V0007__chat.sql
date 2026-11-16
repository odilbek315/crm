-- Chat. Maxfiylik bazaning o'zida majburlanadi: xabar/suhbatni faqat suhbat a'zosi ko'radi (hatto Owner ham begona suhbatni o'qiy olmaydi).

create table chat_conversations (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  kind text not null check (kind in ('direct','group')),
  title text check (title is null or length(title) between 1 and 100),
  direct_key text,                       -- direct suhbat uchun saralangan "uidA:uidB" (takrorlanmaslik)
  created_by uuid not null references users(id),
  created_at timestamptz not null default now(),
  last_message_at timestamptz,
  unique (id, org_id),
  check ((kind = 'direct') = (direct_key is not null)),
  check ((kind = 'group') = (title is not null))
);
create unique index chat_direct_unique on chat_conversations(org_id, direct_key) where direct_key is not null;

create table chat_members (
  conversation_id uuid not null,
  org_id uuid not null references organizations(id),
  user_id uuid not null references users(id),
  role text not null default 'member' check (role in ('member','admin')),
  joined_at timestamptz not null default now(),
  last_read_message_id bigint not null default 0,
  muted boolean not null default false,
  primary key (conversation_id, user_id),
  foreign key (conversation_id, org_id) references chat_conversations(id, org_id) on delete cascade
);
create index chat_members_user on chat_members(user_id, org_id);

create table chat_messages (
  id bigserial primary key,
  org_id uuid not null references organizations(id),
  conversation_id uuid not null,
  sender_id uuid not null references users(id),
  body_enc bytea not null,               -- AES-GCM (kalit korxonaga xos); ochiq matn bazada saqlanmaydi
  reply_to bigint references chat_messages(id),
  created_at timestamptz not null default now(),
  edited_at timestamptz,
  deleted_at timestamptz,
  foreign key (conversation_id, org_id) references chat_conversations(id, org_id) on delete cascade
);
create index chat_messages_conv on chat_messages(conversation_id, id desc);

-- A'zolikni tekshirish: jadval egasi sifatida o'qiydi (chat_members'da FORCE yo'q: rekursiya bo'lmasligi uchun), ilova roli esa siyosatlarga bo'ysunadi
create function chat_is_member(p_conv uuid, p_user uuid) returns boolean
language sql stable security definer set search_path = public, pg_temp as
$$ select p_user is not null and exists (select 1 from chat_members where conversation_id = p_conv and user_id = p_user) $$;

create function chat_is_admin(p_conv uuid, p_user uuid) returns boolean
language sql stable security definer set search_path = public, pg_temp as
$$ select p_user is not null and exists (select 1 from chat_members where conversation_id = p_conv and user_id = p_user and role = 'admin') $$;

alter table chat_conversations enable row level security; alter table chat_conversations force row level security;
alter table chat_messages enable row level security;      alter table chat_messages force row level security;
alter table chat_members enable row level security;       -- FORCE emas (yuqoriga qarang)

create policy c_select on chat_conversations for select using (org_id = app_org_id() and chat_is_member(id, app_user_id()));
create policy c_update on chat_conversations for update using (org_id = app_org_id() and chat_is_member(id, app_user_id()))
  with check (org_id = app_org_id() and chat_is_member(id, app_user_id()));

create policy m_select on chat_members for select using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()));
create policy m_update_self on chat_members for update using (org_id = app_org_id() and user_id = app_user_id())
  with check (org_id = app_org_id() and user_id = app_user_id());

create policy msg_select on chat_messages for select using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()));
create policy msg_insert on chat_messages for insert with check (org_id = app_org_id() and sender_id = app_user_id() and chat_is_member(conversation_id, app_user_id()));
create policy msg_update on chat_messages for update using (org_id = app_org_id() and sender_id = app_user_id())
  with check (org_id = app_org_id() and sender_id = app_user_id());

-- Suhbat yaratish va a'zolarni boshqarish faqat shu funksiyalar orqali (jadvalga to'g'ridan-to'g'ri INSERT/DELETE huquqi yo'q)
create function chat_create_conversation(p_kind text, p_title text, p_members uuid[], p_direct_key text) returns uuid
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); v_id uuid; v_all uuid[]; v_bad int;
begin
  if v_org is null or v_me is null then raise exception 'chat: kontekst kerak'; end if;
  select array(select distinct u from unnest(p_members || v_me) u) into v_all;
  if p_kind = 'direct' and cardinality(v_all) <> 2 then raise exception 'chat: direct suhbat 2 kishilik'; end if;
  if p_kind = 'group' and cardinality(v_all) > 200 then raise exception 'chat: guruh juda katta'; end if;
  -- barcha ishtirokchilar shu korxonaning faol a'zolari bo'lishi shart
  select count(*) into v_bad from unnest(v_all) u
    where not exists (select 1 from memberships m where m.org_id = v_org and m.user_id = u and m.status = 'active');
  if v_bad > 0 then raise exception 'chat: ishtirokchi korxona a''zosi emas' using errcode = 'P0002'; end if;
  if p_kind = 'direct' then
    select id into v_id from chat_conversations where org_id = v_org and direct_key = p_direct_key;
    if v_id is not null then return v_id; end if;
  end if;
  v_id := gen_random_uuid();
  insert into chat_conversations(id, org_id, kind, title, direct_key, created_by) values (v_id, v_org, p_kind, p_title, p_direct_key, v_me);
  insert into chat_members(conversation_id, org_id, user_id, role)
    select v_id, v_org, u, case when u = v_me and p_kind = 'group' then 'admin' else 'member' end from unnest(v_all) u;
  return v_id;
end $$;

create function chat_add_member(p_conv uuid, p_user uuid) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id();
begin
  if not chat_is_admin(p_conv, v_me) then raise exception 'chat: faqat guruh admini' using errcode = '42501'; end if;
  if not exists (select 1 from chat_conversations where id = p_conv and org_id = v_org and kind = 'group') then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not exists (select 1 from memberships m where m.org_id = v_org and m.user_id = p_user and m.status = 'active') then raise exception 'chat: ishtirokchi korxona a''zosi emas' using errcode = 'P0002'; end if;
  insert into chat_members(conversation_id, org_id, user_id) values (p_conv, v_org, p_user) on conflict do nothing;
end $$;

create function chat_remove_member(p_conv uuid, p_user uuid) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id();
begin
  if p_user <> v_me and not chat_is_admin(p_conv, v_me) then raise exception 'chat: faqat guruh admini' using errcode = '42501'; end if;
  if not exists (select 1 from chat_conversations where id = p_conv and org_id = v_org and kind = 'group') then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  delete from chat_members where conversation_id = p_conv and user_id = p_user and org_id = v_org;
end $$;

-- Suhbat a'zolari ro'yxati (faqat a'zo ko'ra oladi)
create function chat_member_ids(p_conv uuid) returns setof uuid
language sql stable security definer set search_path = public, pg_temp as
$$ select user_id from chat_members where conversation_id = p_conv and org_id = app_org_id() and chat_is_member(p_conv, app_user_id()) $$;

grant select on chat_conversations, chat_members to crm_app;
grant update (title, last_message_at) on chat_conversations to crm_app;
grant update (last_read_message_id, muted) on chat_members to crm_app;
grant select, insert on chat_messages to crm_app;
grant update (body_enc, edited_at, deleted_at) on chat_messages to crm_app;
grant usage on sequence chat_messages_id_seq to crm_app;
grant execute on function chat_is_member(uuid,uuid), chat_is_admin(uuid,uuid), chat_create_conversation(text,text,uuid[],text),
  chat_add_member(uuid,uuid), chat_remove_member(uuid,uuid), chat_member_ids(uuid) to crm_app;
