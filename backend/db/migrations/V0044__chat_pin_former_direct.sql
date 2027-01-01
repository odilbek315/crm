-- Sobiq shaxsiy suhbatda qadash/olib tashlash rad etiladi (UAT AB 9-raund kuzatuvi); boshqa yozish so'rovlari kabi 409 "former".
create or replace function chat_pin(p_msg bigint, p_on boolean) returns boolean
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
  -- Sobiq shaxsiy suhbat (ikkinchi tomon korxonadan chiqqan) — faqat tarix, qadash ham yo'q
  if exists (select 1 from chat_conversations where id = m.conversation_id and kind = 'direct')
     and (select count(*) from chat_members where conversation_id = m.conversation_id) < 2 then
    raise exception 'chat: suhbat faqat tarix' using errcode = '55007';
  end if;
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
