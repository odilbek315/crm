-- Taklif havolasini yaratish, yangilash va bekor qilish — faqat guruh admini (UAT AB kuzatuvi).
-- "A'zolar qo'sha oladi" yoqilgan oddiy a'zo havolani faqat ko'radi va nusxa oladi (chat_invite_get o'zgarmagan).
create or replace function chat_set_invite(p_conv uuid, p_hash bytea, p_enc bytea) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); c chat_conversations;
begin
  select * into c from chat_conversations where id = p_conv and org_id = v_org and kind = 'group' for update;
  if not found or not chat_is_member(p_conv, v_me) then raise exception 'chat: guruh topilmadi' using errcode = 'P0002'; end if;
  if not chat_is_admin(p_conv, v_me) then raise exception 'chat: faqat guruh admini' using errcode = '42501'; end if;
  if c.archived_at is not null and p_hash is not null then raise exception 'chat: guruh arxivlangan' using errcode = '55000'; end if;
  update chat_conversations set invite_hash = p_hash, invite_enc = p_enc, invite_created_at = case when p_hash is null then null else now() end where id = p_conv;
end $$;
