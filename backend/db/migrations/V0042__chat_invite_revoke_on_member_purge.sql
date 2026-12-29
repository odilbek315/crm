-- A'zo boshqa yo'l bilan chiqib ketganda ham (korxonadan chiqarish — chat_purge_user, hisobni o'chirish) taklif havolasi bekor:
-- u saqlab qo'ygan havola bilan korxonaga qayta qo'shilgach guruhga qaytib kira olmasin. O'zi chiqishi havolaga tegmaydi.
create function chat_members_revoke_invite() returns trigger
language plpgsql security definer set search_path = public, pg_temp as
$$
begin
  if old.user_id is distinct from app_user_id() then
    update chat_conversations set invite_hash = null, invite_enc = null, invite_created_at = null
     where id = old.conversation_id and invite_hash is not null;
  end if;
  return null;
end $$;
revoke execute on function chat_members_revoke_invite() from public;

create trigger chat_members_revoke_invite after delete on chat_members
  for each row execute function chat_members_revoke_invite();
