-- Chat: guruhni boshqarish (ma'lumot, rasm, a'zolar, adminlar, sozlamalar, arxiv, o'chirish, taklif havolasi), tizim xabarlari,
-- ovozsiz qilish, qadalgan xabarlar. Maxfiylik V0007 dagidek bazada: faqat suhbat a'zosi ko'radi; korxona egasi/admini ham begona
-- guruhni boshqara olmaydi (barcha tekshiruvlar suhbat a'zoligi va guruh ichidagi rolga bog'liq). docs/CHAT_GROUPS.md

-- ---------- suhbat: ma'lumot, sozlamalar, arxiv, taklif ----------
alter table chat_conversations
  add column description_enc bytea,                                 -- shifrlangan tavsif (matn kabi)
  add column photo_key text,                                        -- shifrlangan rasm (saqlashda; qayta kodlangan WebP ≤ 480 px), faqat a'zolarga beriladi
  add column photo_updated_at timestamptz,                          -- rasm versiyasi (URL ?v=)
  add column members_can_edit boolean not null default false,       -- nom/rasm/tavsifni oddiy a'zo ham o'zgartira oladimi
  add column members_can_add boolean not null default false,        -- oddiy a'zo ham qo'sha oladimi (va taklif havolasini ko'radimi)
  add column members_can_pin boolean not null default false,        -- oddiy a'zo ham xabar qadaydimi
  add column history_visible boolean not null default true,         -- yangi a'zo qo'shilishdan oldingi xabarlarni ko'radimi
  add column archived_at timestamptz,                               -- arxiv: faqat o'qish (yozish, reaksiya, ovoz yo'q)
  add column archived_by uuid references users(id),
  add column invite_hash bytea,                                     -- taklif havolasi: SHA-256(token); token o'zi shifrlangan (adminga qayta ko'rsatish uchun)
  add column invite_enc bytea,
  add column invite_created_at timestamptz,
  add constraint chat_photo_pair check ((photo_key is null) = (photo_updated_at is null)),
  add constraint chat_invite_pair check ((invite_hash is null) = (invite_enc is null) and (invite_hash is null or length(invite_hash) = 32)),
  add constraint chat_group_only check (kind = 'group' or (description_enc is null and photo_key is null and archived_at is null and invite_hash is null));
create unique index chat_invite_unique on chat_conversations(invite_hash) where invite_hash is not null;

-- ---------- a'zo: tarix chegarasi, ovozsiz ----------
alter table chat_members
  add column history_from bigint not null default 0,                -- shu id gacha bo'lgan xabarlar a'zoga ko'rinmaydi (tarix yopiq guruhga qo'shilganda)
  add column muted_until timestamptz;                               -- ovozsiz: shu vaqtgacha ('infinity' — doimiy); null — yoqilgan

-- ---------- tizim xabarlari ----------
alter table chat_messages drop constraint chat_messages_kind_check;
alter table chat_messages add constraint chat_messages_kind_check check (kind in ('text','poll','system'));

-- ---------- qadalgan xabarlar ----------
create table chat_pins (
  message_id bigint primary key references chat_messages(id) on delete cascade,
  conversation_id uuid not null,
  org_id uuid not null references organizations(id),
  pinned_by uuid not null references users(id),
  pinned_at timestamptz not null default now(),
  foreign key (conversation_id, org_id) references chat_conversations(id, org_id) on delete cascade
);
create index chat_pins_conv on chat_pins(conversation_id, pinned_at desc);
alter table chat_pins enable row level security; alter table chat_pins force row level security;

-- ---------- yordamchi tekshiruvlar (jadval egasi sifatida o'qiydi: RLS rekursiyasi bo'lmasin) ----------
create function chat_history_from(p_conv uuid, p_user uuid) returns bigint
language sql stable security definer set search_path = public, pg_temp as
$$ select coalesce((select history_from from chat_members where conversation_id = p_conv and user_id = p_user and org_id = app_org_id()), 9223372036854775807) $$;

create function chat_is_archived(p_conv uuid) returns boolean
language sql stable security definer set search_path = public, pg_temp as
$$ select exists (select 1 from chat_conversations where id = p_conv and org_id = app_org_id() and archived_at is not null) $$;

-- Amal huquqi: 'edit' (nom/rasm/tavsif), 'add' (a'zo qo'shish, taklif havolasi), 'pin' (qadash), 'admin' (faqat admin).
-- Shaxsiy suhbatda faqat 'pin' (ikkala tomon). Guruhda: admin — hammasi; oddiy a'zo — sozlama yoqilgan bo'lsa.
create function chat_can(p_conv uuid, p_user uuid, p_action text) returns boolean
language sql stable security definer set search_path = public, pg_temp as
$$
  select coalesce((
    select case
      when c.kind = 'direct' then p_action = 'pin'
      when m.role = 'admin' then true
      when p_action = 'edit' then c.members_can_edit
      when p_action = 'add' then c.members_can_add
      when p_action = 'pin' then c.members_can_pin
      else false end
    from chat_conversations c join chat_members m on m.conversation_id = c.id and m.user_id = p_user
    where c.id = p_conv and c.org_id = app_org_id()), false)
$$;

-- ---------- siyosatlar: tarix chegarasi va arxiv ----------
-- Xabar: a'zo va tarix chegarasidan keyingi. Yangi xabar, tahrir va o'chirish — arxivlanmagan suhbatda.
drop policy msg_select on chat_messages;
create policy msg_select on chat_messages for select
  using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()) and id > chat_history_from(conversation_id, app_user_id()));
drop policy msg_insert on chat_messages;
create policy msg_insert on chat_messages for insert
  with check (org_id = app_org_id() and sender_id = app_user_id() and chat_is_member(conversation_id, app_user_id())
    and (not chat_is_archived(conversation_id) or kind = 'system'));
drop policy msg_update on chat_messages;
create policy msg_update on chat_messages for update using (org_id = app_org_id() and sender_id = app_user_id() and kind <> 'system' and not chat_is_archived(conversation_id))
  with check (org_id = app_org_id() and sender_id = app_user_id());

-- Biriktirma: xabari a'zoga ko'rinadigan bo'lsa (tarix chegarasi — xabar siyosati orqali); yuklash — arxivlanmaganda
drop policy a_select on chat_attachments;
create policy a_select on chat_attachments for select
  using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id())
    and ((message_id is null and uploader_id = app_user_id()) or exists (select 1 from chat_messages m where m.id = chat_attachments.message_id)));
drop policy a_insert on chat_attachments;
create policy a_insert on chat_attachments for insert
  with check (org_id = app_org_id() and uploader_id = app_user_id() and message_id is null and chat_is_member(conversation_id, app_user_id())
    and not chat_is_archived(conversation_id));

-- Reaksiya: ko'rinadigan xabarga, arxivlanmagan suhbatda; ko'rish — ko'rinadigan xabarniki
drop policy r_select on chat_reactions;
create policy r_select on chat_reactions for select
  using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()) and exists (select 1 from chat_messages m where m.id = chat_reactions.message_id));
drop policy r_insert on chat_reactions;
create policy r_insert on chat_reactions for insert
  with check (org_id = app_org_id() and user_id = app_user_id() and chat_is_member(conversation_id, app_user_id()) and not chat_is_archived(conversation_id)
    and exists (select 1 from chat_messages m where m.id = message_id and m.conversation_id = chat_reactions.conversation_id and m.deleted_at is null and m.kind <> 'system'));
drop policy r_delete on chat_reactions;
create policy r_delete on chat_reactions for delete using (org_id = app_org_id() and user_id = app_user_id() and not chat_is_archived(conversation_id));

-- So'rovnoma: ko'rinadigan xabarniki
drop policy p_select on chat_polls;
create policy p_select on chat_polls for select
  using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()) and exists (select 1 from chat_messages m where m.id = chat_polls.message_id));

-- Qadalganlar: ko'rinadigan xabarniki (qadash/olish — chat_pin orqali)
create policy pin_select on chat_pins for select
  using (org_id = app_org_id() and chat_is_member(conversation_id, app_user_id()) and exists (select 1 from chat_messages m where m.id = chat_pins.message_id));

-- Nomni endi faqat chat_update_info o'zgartiradi (oldin har qanday a'zo jadval orqali o'zgartira olardi)
revoke update (title) on chat_conversations from crm_app;
grant update (muted_until) on chat_members to crm_app;
grant select on chat_pins to crm_app;

-- ---------- ovoz berish / xabarni o'chirish: tarix chegarasi va arxiv ----------
create or replace function chat_poll_vote(p_msg bigint, p_options smallint[], p_voter bytea) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_me uuid := app_user_id(); v_org uuid := app_org_id(); p chat_polls; v_opts smallint[];
begin
  if p_voter is null or length(p_voter) <> 32 then raise exception 'chat: voter kaliti' using errcode = '22023'; end if;
  select * into p from chat_polls where message_id = p_msg and org_id = v_org for update;
  if not found or not chat_is_member(p.conversation_id, v_me) or p_msg <= chat_history_from(p.conversation_id, v_me)
     or exists (select 1 from chat_messages m where m.id = p_msg and m.deleted_at is not null) then
    raise exception 'chat: so''rovnoma topilmadi' using errcode = 'P0002';
  end if;
  perform 1 from chat_conversations where id = p.conversation_id for share; -- arxivlash bilan ketma-ket
  if chat_poll_is_closed(p) or chat_is_archived(p.conversation_id) then raise exception 'chat: so''rovnoma yopilgan' using errcode = '55000'; end if;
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

-- Natija va o'z ovozim: faqat ko'rinadigan (tarix chegarasidan keyingi) so'rovnomalar uchun
create or replace function chat_poll_mine(p_msgs bigint[], p_voters bytea[]) returns table(message_id bigint, option_idx smallint)
language sql stable security definer set search_path = public, pg_temp as
$$
  select v.message_id, v.option_idx
    from unnest(p_msgs, p_voters) as k(msg, voter)
    join chat_polls p on p.message_id = k.msg and p.org_id = app_org_id() and chat_is_member(p.conversation_id, app_user_id())
                     and p.message_id > chat_history_from(p.conversation_id, app_user_id())
    join chat_poll_votes v on v.message_id = k.msg and v.voter = k.voter
$$;

create or replace function chat_poll_counts(p_msgs bigint[]) returns table(message_id bigint, option_idx smallint, votes bigint, voters bigint)
language sql stable security definer set search_path = public, pg_temp as
$$
  select o.message_id, o.idx, count(v.voter),
         (select count(distinct x.voter) from chat_poll_votes x where x.message_id = o.message_id)
    from chat_polls p join chat_poll_options o on o.message_id = p.message_id
    left join chat_poll_votes v on v.message_id = o.message_id and v.option_idx = o.idx
   where p.message_id = any(p_msgs) and p.org_id = app_org_id() and chat_is_member(p.conversation_id, app_user_id())
     and p.message_id > chat_history_from(p.conversation_id, app_user_id())
   group by o.message_id, o.idx order by o.message_id, o.idx
$$;

create or replace function chat_poll_close(p_msg bigint) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_me uuid := app_user_id();
begin
  update chat_polls set closed_at = coalesce(closed_at, now())
   where message_id = p_msg and org_id = app_org_id() and created_by = v_me and chat_is_member(conversation_id, v_me)
     and not chat_is_archived(conversation_id);
  if not found then raise exception 'chat: faqat yaratuvchi yopadi' using errcode = '42501'; end if;
end $$;

create or replace function chat_message_purge(p_msg bigint) returns table(storage_key text, thumb_key text)
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_me uuid := app_user_id(); v_org uuid := app_org_id();
begin
  if not exists (select 1 from chat_messages m where m.id = p_msg and m.org_id = v_org and m.sender_id = v_me and m.kind <> 'system'
                   and chat_is_member(m.conversation_id, v_me) and not chat_is_archived(m.conversation_id)) then
    raise exception 'chat: xabar topilmadi' using errcode = 'P0002';
  end if;
  delete from chat_reactions r where r.message_id = p_msg;
  delete from chat_polls p where p.message_id = p_msg;
  delete from chat_pins x where x.message_id = p_msg;
  return query delete from chat_attachments a where a.message_id = p_msg returning a.storage_key, a.thumb_key;
end $$;

-- ---------- a'zolar ----------
-- Qo'shish (bir nechta): huquq 'add', guruh arxivlanmagan, hammasi korxonaning faol a'zosi, jami ≤ 200.
-- Tarix yopiq bo'lsa yangi a'zo hozirgi oxirgi xabargacha ko'rmaydi; ochiq bo'lsa ko'radi, lekin "o'qilmagan" bo'lib to'planmaydi.
-- Qaytadi: haqiqatan qo'shilganlar (allaqachon a'zo bo'lganlar emas).
create function chat_add_members(p_conv uuid, p_users uuid[]) returns uuid[]
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations; v_last bigint; v_added uuid[];
begin
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not chat_can(p_conv, v_me, 'add') then raise exception 'chat: qo''shish huquqi yo''q' using errcode = '42501'; end if;
  if c.archived_at is not null then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  -- for share: bir vaqtda korxonadan chiqarilayotgan odam qo'shilib qolmasin (chiqarish qo'shish tugashini kutadi, so'ng tozalaydi)
  perform 1 from memberships m where m.org_id = v_org and m.user_id = any(p_users) and m.status = 'active' for share;
  if exists (select 1 from unnest(p_users) u
              where not exists (select 1 from memberships m where m.org_id = v_org and m.user_id = u and m.status = 'active')) then
    raise exception 'chat: ishtirokchi korxona a''zosi emas' using errcode = 'P0002';
  end if;
  if (select count(*) from chat_members where conversation_id = p_conv)
     + (select count(distinct u) from unnest(p_users) u where not exists (select 1 from chat_members x where x.conversation_id = p_conv and x.user_id = u)) > 200 then
    raise exception 'chat: guruh juda katta' using errcode = '54000';
  end if;
  select coalesce(max(id), 0) into v_last from chat_messages where conversation_id = p_conv;
  with ins as (
    insert into chat_members(conversation_id, org_id, user_id, history_from, last_read_message_id)
    select p_conv, v_org, u, case when c.history_visible then 0 else v_last end, v_last from (select distinct unnest(p_users) u) x
    on conflict do nothing returning user_id)
  select coalesce(array_agg(user_id), '{}') into v_added from ins;
  return v_added;
end $$;

-- Eski chaqiruv (ilova almashayotgan qisqa vaqt uchun): yangi qoida bilan
create or replace function chat_add_member(p_conv uuid, p_user uuid) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$ begin perform chat_add_members(p_conv, array[p_user]); end $$;

-- Chiqarish / o'zi chiqish. Boshqani — faqat admin va arxivlanmagan guruhda; o'zi — har doim (arxivdagidan ham).
-- Adminlik o'tishi trigger'da (har qanday yo'l bilan chiqilganda ham). Qaytadi: shu chiqishdan keyin admin bo'lgan a'zo (bo'lsa).
create or replace function chat_remove_member(p_conv uuid, p_user uuid) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$ begin perform chat_member_remove(p_conv, p_user); end $$;

create function chat_member_remove(p_conv uuid, p_user uuid) returns uuid
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations; v_before uuid[]; v_new uuid;
begin
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if p_user <> v_me then
    if not chat_is_admin(p_conv, v_me) then raise exception 'chat: faqat guruh admini' using errcode = '42501'; end if;
    if c.archived_at is not null then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  end if;
  select coalesce(array_agg(user_id), '{}') into v_before from chat_members where conversation_id = p_conv and role = 'admin';
  delete from chat_members where conversation_id = p_conv and user_id = p_user and org_id = v_org;
  if not found then raise exception 'chat: a''zo topilmadi' using errcode = 'P0002'; end if;
  -- Chiqarilgan odam saqlab qo'ygan havola bilan qaytib kirmasin: havola bekor bo'ladi (admin yangisini yaratadi)
  if p_user <> v_me then
    update chat_conversations set invite_hash = null, invite_enc = null, invite_created_at = null where id = p_conv;
  end if;
  select user_id into v_new from chat_members where conversation_id = p_conv and role = 'admin' and not (user_id = any(v_before)) limit 1;
  return v_new;
end $$;

-- Adminlik nomzodi: eng oldin qo'shilgan a'zo (bir vaqtda qo'shilganlar ichida — yaratuvchi, so'ng id bo'yicha), p_exclude dan tashqari.
create function chat_admin_candidate(p_conv uuid, p_exclude uuid) returns uuid
language sql stable security definer set search_path = public, pg_temp as
$$
  select m.user_id from chat_members m join chat_conversations c on c.id = m.conversation_id
   where m.conversation_id = p_conv and m.user_id is distinct from p_exclude
   order by m.joined_at, (m.user_id = c.created_by) desc, m.user_id limit 1
$$;

-- Kim admin bo'ladi, agar p_leaving chiqsa: u admin va boshqa admin yo'q bo'lsa — nomzod; aks holda null.
-- Ilova tizim xabarini oldindan yozishi uchun (chiqqan odam keyin yoza olmaydi); trigger bilan bir xil qoida.
create function chat_next_admin(p_conv uuid, p_leaving uuid) returns uuid
language sql stable security definer set search_path = public, pg_temp as
$$
  select case when exists (select 1 from chat_conversations c where c.id = p_conv and c.kind = 'group' and c.org_id = app_org_id())
               and chat_is_member(p_conv, app_user_id())
               and exists (select 1 from chat_members x where x.conversation_id = p_conv and x.user_id = p_leaving and x.role = 'admin')
               and not exists (select 1 from chat_members x where x.conversation_id = p_conv and x.user_id <> p_leaving and x.role = 'admin')
              then chat_admin_candidate(p_conv, p_leaving) end
$$;

-- Oxirgi admin chiqsa (o'zi, chiqarilgan, korxonadan ketgan, hisobini o'chirgan): boshqa admin bo'lmasa — nomzod admin bo'ladi
create function chat_members_keep_admin() returns trigger
language plpgsql security definer set search_path = public, pg_temp as
$$
begin
  if old.role <> 'admin' then return null; end if;
  -- Bir vaqtda ikki admin chiqsa ham (har biri ikkinchisini hali ko'rib) adminsiz qolmasin: suhbat qatori bo'yicha ketma-ket
  perform 1 from chat_conversations where id = old.conversation_id for update;
  if exists (select 1 from chat_conversations c where c.id = old.conversation_id and c.kind = 'group')
     and not exists (select 1 from chat_members m where m.conversation_id = old.conversation_id and m.role = 'admin') then
    update chat_members set role = 'admin'
     where conversation_id = old.conversation_id and user_id = chat_admin_candidate(old.conversation_id, null);
  end if;
  return null;
end $$;
create trigger chat_members_keep_admin after delete on chat_members for each row execute function chat_members_keep_admin();

-- Rol: faqat admin, arxivlanmagan guruhda. Oxirgi adminni oddiy a'zo qilib bo'lmaydi (avval boshqani admin qiling).
create function chat_set_role(p_conv uuid, p_user uuid, p_role text) returns boolean
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations; v_old text;
begin
  if p_role not in ('admin','member') then raise exception 'chat: rol' using errcode = '22023'; end if;
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not chat_is_admin(p_conv, v_me) then raise exception 'chat: faqat guruh admini' using errcode = '42501'; end if;
  if c.archived_at is not null then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  select role into v_old from chat_members where conversation_id = p_conv and user_id = p_user;
  if not found then raise exception 'chat: a''zo topilmadi' using errcode = 'P0002'; end if;
  if v_old = p_role then return false; end if;
  if p_role = 'member' and (select count(*) from chat_members where conversation_id = p_conv and role = 'admin') <= 1 then
    raise exception 'chat: oxirgi admin' using errcode = '23514';
  end if;
  update chat_members set role = p_role where conversation_id = p_conv and user_id = p_user;
  return true;
end $$;

-- ---------- ma'lumot, sozlamalar, rasm ----------
-- Nom va/yoki tavsif (null — o'zgarmaydi; p_clear_desc — tavsifni o'chirish). Huquq 'edit', arxivlanmagan.
create function chat_update_info(p_conv uuid, p_title text, p_desc bytea, p_clear_desc boolean) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations;
begin
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not chat_can(p_conv, v_me, 'edit') then raise exception 'chat: tahrir huquqi yo''q' using errcode = '42501'; end if;
  if c.archived_at is not null then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  update chat_conversations set
    title = coalesce(p_title, title),
    description_enc = case when p_clear_desc then null else coalesce(p_desc, description_enc) end
   where id = p_conv;
end $$;

-- Sozlamalar: faqat admin (null — o'zgarmaydi)
create function chat_update_settings(p_conv uuid, p_edit boolean, p_add boolean, p_pin boolean, p_history boolean) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations;
begin
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not chat_is_admin(p_conv, v_me) then raise exception 'chat: faqat guruh admini' using errcode = '42501'; end if;
  if c.archived_at is not null then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  update chat_conversations set
    members_can_edit = coalesce(p_edit, members_can_edit), members_can_add = coalesce(p_add, members_can_add),
    members_can_pin = coalesce(p_pin, members_can_pin), history_visible = coalesce(p_history, history_visible)
   where id = p_conv;
end $$;

-- Rasm (null — olib tashlash). Huquq 'edit', arxivlanmagan. Qaytadi: saqlashdan o'chiriladigan eski kalit (bo'lsa).
create function chat_set_photo(p_conv uuid, p_key text) returns text
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations;
begin
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not chat_can(p_conv, v_me, 'edit') then raise exception 'chat: tahrir huquqi yo''q' using errcode = '42501'; end if;
  if c.archived_at is not null then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  update chat_conversations set photo_key = p_key, photo_updated_at = case when p_key is null then null else clock_timestamp() end
   where id = p_conv;
  return c.photo_key;
end $$;

-- Rasm kaliti: faqat a'zoga
create function chat_photo_key(p_conv uuid) returns text
language sql stable security definer set search_path = public, pg_temp as
$$ select photo_key from chat_conversations where id = p_conv and org_id = app_org_id() and photo_key is not null and chat_is_member(p_conv, app_user_id()) $$;

-- ---------- arxiv va o'chirish ----------
create function chat_set_archived(p_conv uuid, p_archived boolean) returns boolean
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations;
begin
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not chat_is_admin(p_conv, v_me) then raise exception 'chat: faqat guruh admini' using errcode = '42501'; end if;
  if (c.archived_at is not null) = p_archived then return false; end if;
  update chat_conversations set archived_at = case when p_archived then now() end, archived_by = case when p_archived then v_me end,
    invite_hash = case when p_archived then null else invite_hash end, invite_enc = case when p_archived then null else invite_enc end,
    invite_created_at = case when p_archived then null else invite_created_at end
   where id = p_conv;
  return true;
end $$;

-- Butunlay o'chirish: faqat admin. Xabarlar, fayllar, so'rovnomalar, reaksiyalar, qadalganlar — kaskad bilan.
-- Qaytadi: a'zolar (xabar berish uchun) va saqlashdan o'chiriladigan fayl kalitlari.
-- p_only_if_sole: oxirgi a'zo chiqayotganda — qulf ostida yana tekshiriladi (shu orada kimdir qo'shilgan bo'lsa — 55006, oddiy chiqish).
create function chat_delete_group(p_conv uuid, p_only_if_sole boolean default false) returns table(member_id uuid, storage_key text)
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); v_members uuid[]; v_keys text[];
begin
  perform 1 from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if p_only_if_sole and exists (select 1 from chat_members where conversation_id = p_conv and user_id <> v_me) then
    raise exception 'chat: guruhda boshqa a''zo bor' using errcode = '55006';
  end if;
  if not chat_is_admin(p_conv, v_me) then raise exception 'chat: faqat guruh admini' using errcode = '42501'; end if;
  select coalesce(array_agg(user_id), '{}') into v_members from chat_members where conversation_id = p_conv;
  select coalesce(array_agg(k), '{}') into v_keys from (
    select a.storage_key k from chat_attachments a where a.conversation_id = p_conv
    union all select a.thumb_key from chat_attachments a where a.conversation_id = p_conv and a.thumb_key is not null
    union all select c.photo_key from chat_conversations c where c.id = p_conv and c.photo_key is not null) q;
  delete from chat_conversations where id = p_conv and org_id = v_org;
  return query select u, null::text from unnest(v_members) u union all select null::uuid, k from unnest(v_keys) k;
end $$;

-- A'zosi qolmagan guruhlar (fon tozalovchisi, korxona kontekstisiz): o'chiriladi, fayl kalitlari qaytariladi
create function chat_sweep_empty_groups() returns table(storage_key text)
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_id uuid;
begin
  for v_id in select c.id from chat_conversations c
               where c.kind = 'group' and not exists (select 1 from chat_members m where m.conversation_id = c.id) loop
    perform 1 from chat_conversations where id = v_id for update;
    -- qulfdan keyin qayta (yangi so'rov — yangi holat): shu orada qo'shilgan bo'lsa tegilmaydi
    continue when not found or exists (select 1 from chat_members m where m.conversation_id = v_id);
    return query
      select a.storage_key from chat_attachments a where a.conversation_id = v_id
      union all select a.thumb_key from chat_attachments a where a.conversation_id = v_id and a.thumb_key is not null
      union all select c.photo_key from chat_conversations c where c.id = v_id and c.photo_key is not null;
    delete from chat_conversations where id = v_id;
  end loop;
end $$;

-- ---------- taklif havolasi ----------
-- Yaratish/almashtirish (p_hash null — bekor qilish). Huquq 'add', arxivlanmagan.
create function chat_set_invite(p_conv uuid, p_hash bytea, p_enc bytea) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations;
begin
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not chat_can(p_conv, v_me, 'add') then raise exception 'chat: qo''shish huquqi yo''q' using errcode = '42501'; end if;
  if c.archived_at is not null and p_hash is not null then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  update chat_conversations set invite_hash = p_hash, invite_enc = p_enc, invite_created_at = case when p_hash is null then null else now() end where id = p_conv;
end $$;

create function chat_invite_get(p_conv uuid) returns bytea
language plpgsql stable security definer set search_path = public, pg_temp as
$$
begin
  if not chat_can(p_conv, app_user_id(), 'add') then raise exception 'chat: qo''shish huquqi yo''q' using errcode = '42501'; end if;
  return (select invite_enc from chat_conversations where id = p_conv and org_id = app_org_id());
end $$;

-- Havola bo'yicha ko'rish (faqat joriy korxonaning faol a'zosiga, arxivlanmagan guruh)
create function chat_invite_preview(p_hash bytea) returns table(id uuid, title text, members int, is_member boolean, photo_v timestamptz)
language sql stable security definer set search_path = public, pg_temp as
$$
  select c.id, c.title, (select count(*)::int from chat_members m where m.conversation_id = c.id), chat_is_member(c.id, app_user_id()), c.photo_updated_at
    from chat_conversations c
   where c.invite_hash = p_hash and c.org_id = app_org_id() and c.kind = 'group' and c.archived_at is null
     and exists (select 1 from chat_members x where x.conversation_id = c.id) -- a'zosi qolmagan (tozalanishi kutilayotgan) guruhga — yo'q
     and exists (select 1 from memberships m where m.org_id = app_org_id() and m.user_id = app_user_id() and m.status = 'active')
$$;

-- Havola bo'yicha qo'shilish. Qaytadi: (guruh, yangi qo'shildimi).
create function chat_join_by_invite(p_hash bytea) returns table(conversation_id uuid, joined boolean)
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations; v_last bigint;
begin
  if v_org is null or v_me is null then raise exception 'chat: kontekst kerak'; end if;
  select * into c from chat_conversations x where x.invite_hash = p_hash and x.org_id = v_org and x.kind = 'group' and x.archived_at is null for update;
  if not found or not exists (select 1 from chat_members x where x.conversation_id = c.id)
     or not exists (select 1 from memberships m where m.org_id = v_org and m.user_id = v_me and m.status = 'active' for share) then
    raise exception 'chat: havola topilmadi' using errcode = 'P0002';
  end if;
  if chat_is_member(c.id, v_me) then return query select c.id, false; return; end if;
  if (select count(*) from chat_members where chat_members.conversation_id = c.id) >= 200 then raise exception 'chat: guruh juda katta' using errcode = '54000'; end if;
  select coalesce(max(id), 0) into v_last from chat_messages where chat_messages.conversation_id = c.id;
  insert into chat_members(conversation_id, org_id, user_id, history_from, last_read_message_id)
    values (c.id, v_org, v_me, case when c.history_visible then 0 else v_last end, v_last);
  return query select c.id, true;
end $$;

-- ---------- qadash ----------
-- Qadash/olish. Shaxsiy suhbatda ikkala tomon; guruhda — 'pin' huquqi. Ko'rinadigan, o'chirilmagan, tizim xabari bo'lmagan xabar.
-- Bir suhbatda 10 tagacha. Qaytadi: holat o'zgardimi.
create function chat_pin(p_msg bigint, p_on boolean) returns boolean
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); v_conv uuid; m chat_messages;
begin
  select conversation_id into v_conv from chat_messages where id = p_msg and org_id = v_org;
  if not found or not chat_is_member(v_conv, v_me) then raise exception 'chat: xabar topilmadi' using errcode = 'P0002'; end if;
  perform 1 from chat_conversations where id = v_conv for update; -- chegarani parallel so'rovlar ham buzmasin; o'chirish bilan ketma-ket
  select * into m from chat_messages where id = p_msg;
  if not found or m.id <= chat_history_from(m.conversation_id, v_me) or m.deleted_at is not null or m.kind = 'system' then
    raise exception 'chat: xabar topilmadi' using errcode = 'P0002';
  end if;
  if not chat_can(m.conversation_id, v_me, 'pin') then raise exception 'chat: qadash huquqi yo''q' using errcode = '42501'; end if;
  if chat_is_archived(m.conversation_id) then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  if p_on then
    if exists (select 1 from chat_pins where message_id = p_msg) then return false; end if;
    -- Chegaradan oshsa eng eskisi avtomatik olinadi (ko'rinmaydigan eski qadalgan xabarlar ham joyni abadiy band qilmaydi)
    delete from chat_pins where message_id in (
      select message_id from chat_pins where conversation_id = m.conversation_id order by pinned_at desc offset 9);
    insert into chat_pins(message_id, conversation_id, org_id, pinned_by) values (p_msg, m.conversation_id, v_org, v_me);
    return true;
  end if;
  delete from chat_pins where message_id = p_msg;
  return found;
end $$;

-- Mavjud guruhlar: oldingi qoidada oxirgi admin chiqib ketgan bo'lishi mumkin — a'zosi bor, admini yo'q guruhlarga nomzod admin bo'ladi
update chat_members cm set role = 'admin'
  from chat_conversations c
 where c.id = cm.conversation_id and c.kind = 'group'
   and not exists (select 1 from chat_members x where x.conversation_id = c.id and x.role = 'admin')
   and cm.user_id = chat_admin_candidate(c.id, null);

grant execute on function chat_next_admin(uuid,uuid), chat_history_from(uuid,uuid), chat_is_archived(uuid), chat_can(uuid,uuid,text), chat_add_members(uuid,uuid[]),
  chat_member_remove(uuid,uuid), chat_set_role(uuid,uuid,text), chat_update_info(uuid,text,bytea,boolean), chat_update_settings(uuid,boolean,boolean,boolean,boolean),
  chat_set_photo(uuid,text), chat_photo_key(uuid), chat_set_archived(uuid,boolean), chat_delete_group(uuid,boolean), chat_set_invite(uuid,bytea,bytea),
  chat_invite_get(uuid), chat_invite_preview(bytea), chat_join_by_invite(bytea), chat_pin(bigint,boolean), chat_sweep_empty_groups() to crm_app;
revoke execute on function chat_admin_candidate(uuid,uuid), chat_next_admin(uuid,uuid), chat_history_from(uuid,uuid), chat_is_archived(uuid), chat_can(uuid,uuid,text), chat_add_members(uuid,uuid[]),
  chat_member_remove(uuid,uuid), chat_set_role(uuid,uuid,text), chat_update_info(uuid,text,bytea,boolean), chat_update_settings(uuid,boolean,boolean,boolean,boolean),
  chat_set_photo(uuid,text), chat_photo_key(uuid), chat_set_archived(uuid,boolean), chat_delete_group(uuid,boolean), chat_set_invite(uuid,bytea,bytea),
  chat_invite_get(uuid), chat_invite_preview(bytea), chat_join_by_invite(bytea), chat_pin(bigint,boolean), chat_sweep_empty_groups(),
  chat_members_keep_admin() from public;
