-- Taklif havolasini huquq kamayganda ham bekor qilish (V0040 ga qo'shimcha, xavfsizlik ko'rigi):
-- havolani ko'rgan oddiy a'zo "a'zolar qo'sha oladi" o'chirilgach yoki admin adminlikdan olingach uni boshqalarga tarqata olmasin.

create or replace function chat_update_settings(p_conv uuid, p_edit boolean, p_add boolean, p_pin boolean, p_history boolean) returns void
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
  -- A'zolar endi qo'sha olmaydi: ular ko'rgan havola bekor (admin yangisini yaratadi)
  if c.members_can_add and p_add is false then
    update chat_conversations set invite_hash = null, invite_enc = null, invite_created_at = null where id = p_conv;
  end if;
end $$;

create or replace function chat_set_role(p_conv uuid, p_user uuid, p_role text) returns boolean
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
  -- Adminlikdan olingan va a'zolar qo'sha olmaydi: u ko'rgan havola bekor
  if p_role = 'member' and not c.members_can_add then
    update chat_conversations set invite_hash = null, invite_enc = null, invite_created_at = null where id = p_conv;
  end if;
  return true;
end $$;
