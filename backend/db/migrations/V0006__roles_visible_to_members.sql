-- Foydalanuvchi o'z a'zoligidagi rolni korxona konteksti tanlanmasdan ham ko'ra olishi kerak
-- (login, korxona tanlash, taklif qabul qilish). Faqat o'ziga biriktirilgan rol ko'rinadi, boshqa korxona rollari emas.
drop policy r_select on roles;
create policy r_select on roles for select using (
  org_id is null
  or org_id = app_org_id()
  or exists (select 1 from memberships m where m.role_id = roles.id and m.user_id = app_user_id())
);
