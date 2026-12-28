-- Chat: biriktirmalar (rasm/fayl), reaksiyalar, so'rovnoma/viktorina. Maxfiylik V0007 dagidek bazada: faqat suhbat a'zosi ko'radi.

alter table chat_messages add column kind text not null default 'text' check (kind in ('text','poll'));

-- ---------- biriktirmalar ----------
-- Fayl diskda shifrlangan (kalit korxonaga xos, AAD = id). Nom ham shifrlangan. message_id null — hali yuborilmagan (faqat yuklovchiga ko'rinadi).
create table chat_attachments (
  id uuid primary key,
  org_id uuid not null references organizations(id),
  conversation_id uuid not null,
  uploader_id uuid not null references users(id),
  message_id bigint references chat_messages(id) on delete cascade,
  position smallint check (position between 0 and 9),
  kind text not null check (kind in ('image','file')),
  name_enc bytea not null,
  content_type text not null check (length(content_type) <= 100),
  size bigint not null check (size > 0),
  width int check (width > 0), height int check (height > 0),
  storage_key text not null,
  thumb_key text,
  thumb_size bigint,
  created_at timestamptz not null default now(),
  foreign key (conversation_id, org_id) references chat_conversations(id, org_id) on delete cascade,
  check ((thumb_key is null) = (thumb_size is null)),
  check ((message_id is null) = (position is null))
);
create index chat_attachments_msg on chat_attachments(message_id, position) where message_id is not null;
create index chat_attachments_pending on chat_attachments(uploader_id, created_at) where message_id is null;
create unique index chat_attachments_slot on chat_attachments(message_id, position) where message_id is not null;

alter table chat_attachments enable row level security; alter table chat_attachments force row level security;
create policy a_select on chat_attachments for select
  using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()) and (message_id is not null or uploader_id = app_user_id()));
create policy a_insert on chat_attachments for insert
  with check (org_id = app_org_id() and uploader_id = app_user_id() and message_id is null and chat_is_member(conversation_id, app_user_id()));
-- Bog'lash: faqat o'z yuborilmagan faylini, shu suhbatdagi o'z xabariga
create policy a_update on chat_attachments for update
  using (org_id = app_org_id() and uploader_id = app_user_id() and message_id is null)
  with check (org_id = app_org_id() and uploader_id = app_user_id() and chat_is_member(conversation_id, app_user_id())
    and exists (select 1 from chat_messages m where m.id = message_id and m.conversation_id = chat_attachments.conversation_id and m.sender_id = app_user_id() and m.deleted_at is null));
create policy a_delete on chat_attachments for delete
  using (org_id = app_org_id() and uploader_id = app_user_id() and message_id is null and chat_is_member(conversation_id, app_user_id()));

-- ---------- reaksiyalar ----------
create table chat_reactions (
  message_id bigint not null references chat_messages(id) on delete cascade,
  user_id uuid not null references users(id),
  emoji text not null check (length(emoji) between 1 and 32),
  org_id uuid not null references organizations(id),
  conversation_id uuid not null,
  created_at timestamptz not null default now(),
  primary key (message_id, user_id, emoji),
  foreign key (conversation_id, org_id) references chat_conversations(id, org_id) on delete cascade
);
alter table chat_reactions enable row level security; alter table chat_reactions force row level security;
create policy r_select on chat_reactions for select using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()));
create policy r_insert on chat_reactions for insert
  with check (org_id = app_org_id() and user_id = app_user_id() and chat_is_member(conversation_id, app_user_id())
    and exists (select 1 from chat_messages m where m.id = message_id and m.conversation_id = chat_reactions.conversation_id and m.deleted_at is null));
create policy r_delete on chat_reactions for delete using (org_id = app_org_id() and user_id = app_user_id());

-- ---------- so'rovnoma / viktorina ----------
create table chat_polls (
  message_id bigint primary key references chat_messages(id) on delete cascade,
  org_id uuid not null references organizations(id),
  conversation_id uuid not null,
  kind text not null check (kind in ('poll','quiz')),
  anonymous boolean not null,
  multiple boolean not null default false,
  correct_option smallint,
  explanation_enc bytea,
  option_count smallint not null check (option_count between 2 and 10),
  closes_at timestamptz,
  closed_at timestamptz,
  created_by uuid not null references users(id),
  created_at timestamptz not null default now(),
  foreign key (conversation_id, org_id) references chat_conversations(id, org_id) on delete cascade,
  check ((kind = 'quiz') = (correct_option is not null)),
  check (correct_option is null or (correct_option >= 0 and correct_option < option_count)),
  check (not (kind = 'quiz' and multiple)),
  check (explanation_enc is null or kind = 'quiz')
);
create table chat_poll_options (
  message_id bigint not null references chat_polls(message_id) on delete cascade,
  idx smallint not null check (idx between 0 and 9),
  org_id uuid not null references organizations(id),
  text_enc bytea not null,
  primary key (message_id, idx)
);
-- Ovoz beruvchi kaliti voter = HMAC(server kaliti, so'rovnoma + foydalanuvchi): kalit bazada YO'Q (muhitdagi Auth:DataKey'dan).
-- Anonim so'rovnomada user_id saqlanmaydi — baza nusxasi yoki to'g'ridan-to'g'ri SQL bilan ham kim nimaga ovoz bergani aniqlanmaydi.
create table chat_poll_votes (
  message_id bigint not null references chat_polls(message_id) on delete cascade,
  voter bytea not null check (length(voter) = 32),
  user_id uuid references users(id),       -- faqat anonim bo'lmagan so'rovnomada
  option_idx smallint not null,
  org_id uuid not null references organizations(id),
  created_at timestamptz not null default now(),
  primary key (message_id, voter, option_idx),
  foreign key (message_id, option_idx) references chat_poll_options(message_id, idx) on delete cascade
);

alter table chat_polls enable row level security;        alter table chat_polls force row level security;
alter table chat_poll_options enable row level security; alter table chat_poll_options force row level security;
alter table chat_poll_votes enable row level security;   alter table chat_poll_votes force row level security;

create policy p_select on chat_polls for select using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()));
create policy p_insert on chat_polls for insert
  with check (org_id = app_org_id() and created_by = app_user_id() and chat_is_member(conversation_id, app_user_id())
    and exists (select 1 from chat_messages m where m.id = message_id and m.conversation_id = chat_polls.conversation_id and m.sender_id = app_user_id() and m.kind = 'poll'));

create policy o_select on chat_poll_options for select
  using (org_id = app_org_id() and exists (select 1 from chat_polls p where p.message_id = chat_poll_options.message_id));
create policy o_insert on chat_poll_options for insert
  with check (org_id = app_org_id() and exists (select 1 from chat_polls p where p.message_id = chat_poll_options.message_id and p.created_by = app_user_id() and chat_poll_options.idx < p.option_count));

-- Ovozlar: to'g'ridan-to'g'ri faqat anonim bo'lmagan so'rovnomaniki (a'zoga). O'z ovozi — chat_poll_mine (voter kaliti bilan).
create policy v_select on chat_poll_votes for select
  using (org_id = app_org_id() and user_id is not null
    and exists (select 1 from chat_polls p where p.message_id = chat_poll_votes.message_id and not p.anonymous));

create function chat_poll_is_closed(p chat_polls) returns boolean language sql stable as
$$ select p.closed_at is not null or (p.closes_at is not null and p.closes_at <= now()) $$;

-- Ovoz berish (eski ovozlar almashtiriladi). p_voter — ilova hisoblagan HMAC. Xatolar: P0002 topilmadi, 22023 noto'g'ri variant,
-- 55000 yopilgan, 23505 viktorinada qayta ovoz.
create function chat_poll_vote(p_msg bigint, p_options smallint[], p_voter bytea) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_me uuid := app_user_id(); v_org uuid := app_org_id(); p chat_polls; v_opts smallint[];
begin
  if p_voter is null or length(p_voter) <> 32 then raise exception 'chat: voter kaliti' using errcode = '22023'; end if;
  select * into p from chat_polls where message_id = p_msg and org_id = v_org for update;
  if not found or not chat_is_member(p.conversation_id, v_me)
     or exists (select 1 from chat_messages m where m.id = p_msg and m.deleted_at is not null) then
    raise exception 'chat: so''rovnoma topilmadi' using errcode = 'P0002';
  end if;
  if chat_poll_is_closed(p) then raise exception 'chat: so''rovnoma yopilgan' using errcode = '55000'; end if;
  select coalesce(array_agg(distinct o order by o), '{}') into v_opts from unnest(coalesce(p_options, '{}')) o;
  if exists (select 1 from unnest(v_opts) o where o < 0 or o >= p.option_count) then raise exception 'chat: noto''g''ri variant' using errcode = '22023'; end if;
  if p.kind = 'quiz' then
    if cardinality(v_opts) <> 1 then raise exception 'chat: viktorinada bitta javob' using errcode = '22023'; end if;
    if exists (select 1 from chat_poll_votes where message_id = p_msg and voter = p_voter) then raise exception 'chat: javob berilgan' using errcode = '23505'; end if;
  elsif not p.multiple and cardinality(v_opts) > 1 then
    raise exception 'chat: bitta variant' using errcode = '22023';
  end if;
  delete from chat_poll_votes where message_id = p_msg and voter = p_voter;
  insert into chat_poll_votes(message_id, voter, user_id, option_idx, org_id)
    select p_msg, p_voter, case when p.anonymous then null else v_me end, o, v_org from unnest(v_opts) o;
end $$;

-- O'z ovozlarim: (so'rovnoma, voter) juftlari bo'yicha, faqat a'zo bo'lgan so'rovnomalar
create function chat_poll_mine(p_msgs bigint[], p_voters bytea[]) returns table(message_id bigint, option_idx smallint)
language sql stable security definer set search_path = public, pg_temp as
$$
  select v.message_id, v.option_idx
    from unnest(p_msgs, p_voters) as k(msg, voter)
    join chat_polls p on p.message_id = k.msg and p.org_id = app_org_id() and chat_is_member(p.conversation_id, app_user_id())
    join chat_poll_votes v on v.message_id = k.msg and v.voter = k.voter
$$;

create function chat_poll_close(p_msg bigint) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_me uuid := app_user_id();
begin
  update chat_polls set closed_at = coalesce(closed_at, now())
   where message_id = p_msg and org_id = app_org_id() and created_by = v_me and chat_is_member(conversation_id, v_me);
  if not found then raise exception 'chat: faqat yaratuvchi yopadi' using errcode = '42501'; end if;
end $$;

-- Natijalar (anonimlikni buzmasdan): faqat a'zo ko'radigan so'rovnomalar, variant bo'yicha soni va jami ovoz berganlar
create function chat_poll_counts(p_msgs bigint[]) returns table(message_id bigint, option_idx smallint, votes bigint, voters bigint)
language sql stable security definer set search_path = public, pg_temp as
$$
  select o.message_id, o.idx, count(v.voter),
         (select count(distinct x.voter) from chat_poll_votes x where x.message_id = o.message_id)
    from chat_polls p join chat_poll_options o on o.message_id = p.message_id
    left join chat_poll_votes v on v.message_id = o.message_id and v.option_idx = o.idx
   where p.message_id = any(p_msgs) and p.org_id = app_org_id() and chat_is_member(p.conversation_id, app_user_id())
   group by o.message_id, o.idx order by o.message_id, o.idx
$$;

-- Xabar o'chirilganda: reaksiya, so'rovnoma va biriktirmalar ham o'chadi (faqat yuboruvchi). Saqlashdagi fayl kalitlari qaytariladi.
create function chat_message_purge(p_msg bigint) returns table(storage_key text, thumb_key text)
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_me uuid := app_user_id(); v_org uuid := app_org_id();
begin
  if not exists (select 1 from chat_messages m where m.id = p_msg and m.org_id = v_org and m.sender_id = v_me and chat_is_member(m.conversation_id, v_me)) then
    raise exception 'chat: xabar topilmadi' using errcode = 'P0002';
  end if;
  delete from chat_reactions r where r.message_id = p_msg;
  delete from chat_polls p where p.message_id = p_msg;
  return query delete from chat_attachments a where a.message_id = p_msg returning a.storage_key, a.thumb_key;
end $$;

-- Korxonaning chat fayllari egallagan joy (kvota uchun; RLS'siz yig'indi, faqat joriy korxona)
create function chat_storage_used() returns bigint
language sql stable security definer set search_path = public, pg_temp as
$$ select coalesce(sum(size + coalesce(thumb_size, 0)), 0)::bigint from chat_attachments where org_id = app_org_id() $$;

-- Fon tozalovchisi: muddati o'tgan yuborilmagan biriktirmalar (korxona kontekstisiz ishlaydi)
create function chat_sweep_pending(p_older_than interval) returns table(storage_key text, thumb_key text)
language sql security definer set search_path = public, pg_temp as
$$ delete from chat_attachments a where a.message_id is null and a.created_at < now() - greatest(p_older_than, interval '24 hours') returning a.storage_key, a.thumb_key $$;

-- Tarif foydalanishi: fayl joyiga chat fayllari ham kiradi (hujjatlar + chat, MB)
create or replace function org_usage(p_org uuid) returns jsonb language sql stable security definer set search_path = pg_catalog, public as $$
  select jsonb_build_object(
    'users', (select count(*) from memberships where org_id = p_org)
           + (select count(*) from invites i where i.org_id = p_org and i.accepted_at is null and i.expires_at > now()
                and not exists (select 1 from memberships m join users u on u.id = m.user_id where m.org_id = p_org and lower(u.email) = lower(i.email))),
    'members', (select count(*) from memberships where org_id = p_org),
    'customers', (select count(*) from customers where org_id = p_org and deleted_at is null),
    'pipelines', greatest(1, (select count(*) from pipelines where org_id = p_org and archived_at is null)),
    'storage_mb', (select ceil((coalesce((select sum(size) from documents where org_id = p_org and storage_key is not null and deleted_at is null), 0)
                              + coalesce((select sum(size + coalesce(thumb_size, 0)) from chat_attachments where org_id = p_org), 0)) / 1048576.0)::bigint))
$$;

grant select, insert, delete on chat_attachments to crm_app;
grant update (message_id, position) on chat_attachments to crm_app;
grant select, insert, delete on chat_reactions to crm_app;
grant select, insert on chat_polls to crm_app;
grant select, insert on chat_poll_options to crm_app;
grant select on chat_poll_votes to crm_app;
grant execute on function chat_poll_vote(bigint, smallint[], bytea), chat_poll_close(bigint), chat_poll_counts(bigint[]), chat_poll_mine(bigint[], bytea[]),
  chat_message_purge(bigint), chat_storage_used(), chat_sweep_pending(interval) to crm_app;
revoke execute on function chat_poll_vote(bigint, smallint[], bytea), chat_poll_close(bigint), chat_poll_counts(bigint[]), chat_poll_mine(bigint[], bytea[]),
  chat_message_purge(bigint), chat_storage_used(), chat_sweep_pending(interval) from public;
