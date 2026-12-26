-- O'z korxonasini yaratish (taklif orqali kelgan yoki allaqachon korxonasi bor foydalanuvchi).
-- 1) Platforma sozlamalari: kalit → qiymat (admin o'zgartiradi, har o'zgarish platform_audit ga yoziladi).
-- 2) Yangi korxona tarifi: ro'yxatdan o'tishda — 14 kunlik sinov (avvalgidek); tizimga kirgan foydalanuvchi qo'shimcha
--    korxona yaratganda — darhol bepul tarif (ilova tranzaksiyada app.new_org_plan='free' qo'yadi).

create table platform_settings (
  key text primary key check (key ~ '^[a-z][a-z0-9_.]{1,63}$'),
  value jsonb not null,
  updated_at timestamptz not null default now(),
  updated_by uuid references users(id)
);
revoke all on platform_settings from public;
-- Ilova roli to'g'ridan-to'g'ri o'qiy/yoza olmaydi (faqat quyidagi funksiyalar orqali)
alter table platform_settings enable row level security; alter table platform_settings force row level security;
create policy owner_all on platform_settings to current_user using (true) with check (true);

insert into platform_settings(key, value) values ('orgs.max_per_user', '3');

create function platform_setting(p_key text) returns jsonb
language sql stable security definer set search_path = public, pg_temp as $$
  select value from platform_settings where key = p_key
$$;

create function platform_settings_list() returns table(key text, value jsonb, updated_at timestamptz)
language sql stable security definer set search_path = public, pg_temp as $$
  select key, value, updated_at from platform_settings order by key
$$;

create function platform_set_setting(p_admin uuid, p_key text, p_value jsonb, p_ip text)
returns void language plpgsql security definer set search_path = public, pg_temp as $$
declare old jsonb;
begin
  select value into old from platform_settings where key = p_key;
  if not found then raise exception 'unknown setting %', p_key using errcode = '22023'; end if;
  update platform_settings set value = p_value, updated_at = now(), updated_by = p_admin where key = p_key;
  insert into platform_audit(admin_user_id, action, data, ip)
  values (p_admin, 'setting.set', jsonb_build_object('key', p_key, 'old', old, 'new', p_value), p_ip);
end $$;

revoke all on function platform_setting(text), platform_settings_list(), platform_set_setting(uuid, text, jsonb, text) from public;
grant execute on function platform_setting(text), platform_settings_list(), platform_set_setting(uuid, text, jsonb, text) to crm_app;

-- Yangi korxona obunasi: odatda sinov; app.new_org_plan='free' bo'lsa (shu tranzaksiyada) — bepul, faol.
-- Bu sozlamani faqat ilova qo'ya oladi va u faqat shu tranzaksiyada yaratilayotgan korxonaga ta'sir qiladi (tarifni pasaytiradi, ko'tarmaydi).
create or replace function org_subscription_default() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
begin
  if coalesce(current_setting('app.new_org_plan', true), '') = 'free' then
    insert into org_subscriptions(org_id, plan_code, status, note) values (NEW.id, 'free', 'active', 'own-org');
  else
    insert into org_subscriptions(org_id, plan_code, status, trial_ends_at) values (NEW.id, 'business', 'trial', now() + interval '14 days');
  end if;
  return NEW;
end $$;
