-- Korxonadan chiqarilgan/chiqqan a'zoning suhbat a'zoliklari o'chiriladi (qayta qo'shilsa eski shaxsiy suhbatlarga qaytmaydi).
-- Faqat foydalanuvchining shu korxonada faol a'zoligi YO'Q bo'lganda ishlaydi (a'zolik o'chirilgan tranzaksiyada chaqiriladi).
create function chat_purge_user(p_user uuid) returns void
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id();
begin
  if v_org is null then raise exception 'chat: kontekst kerak'; end if;
  if exists (select 1 from memberships m where m.org_id = v_org and m.user_id = p_user and m.status = 'active') then
    raise exception 'chat: foydalanuvchi hali a''zo' using errcode = '42501';
  end if;
  delete from chat_members where org_id = v_org and user_id = p_user;
end $$;
grant execute on function chat_purge_user(uuid) to crm_app;
