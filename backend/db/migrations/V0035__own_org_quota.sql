-- Korxona egaligi limiti (platform_settings 'orgs.max_per_user') — bitta funksiya, uni egalik beradigan barcha yo'llar
-- chaqiradi: o'z korxonasini yaratish va egalikni topshirish (qabul qiluvchi uchun).
-- Foydalanuvchi bo'yicha advisory lock oladi (chaqiruvchi tranzaksiya oxirigacha) — parallel so'rovlar navbatga turadi.
-- Hisob RLS'dan tashqarida (foydalanuvchining barcha korxonalari), o'chirilishi kutilayotganlar ham hisoblanadi
-- (bekor qilinsa qaytadi), faqat purged hisoblanmaydi.
create function own_org_quota(p_user uuid) returns table(owned bigint, max_orgs int)
language plpgsql volatile security definer set search_path = public, pg_temp as $$
begin
  perform pg_advisory_xact_lock(hashtextextended('own-org:' || p_user::text, 0));
  return query
    select (select count(*) from memberships m join organizations o on o.id = m.org_id
             where m.user_id = p_user and m.is_owner and o.status <> 'purged'),
           coalesce((select (value #>> '{}')::int from platform_settings where key = 'orgs.max_per_user'), 3);
end $$;
revoke all on function own_org_quota(uuid) from public;
grant execute on function own_org_quota(uuid) to crm_app;
