-- Profil: rasm va "o'zim haqimda" — foydalanuvchiga (hamma korxonada bir xil); lavozim va telefon — a'zolikka (har korxonada alohida).
-- Telefonni hamkasblar ko'rishini egasi o'zi tanlaydi (phone_visible); belgi qo'yilmasa raqamni faqat Ega va Adminlar ko'radi.
alter table users
  add column avatar_key text,
  add column avatar_type text check (avatar_type in ('image/jpeg','image/png','image/webp')),
  add column avatar_updated_at timestamptz,
  add column about text check (char_length(about) <= 500),
  add constraint users_avatar_consistent check ((avatar_key is null) = (avatar_type is null) and (avatar_key is null) = (avatar_updated_at is null));

alter table memberships
  add column job_title text check (char_length(job_title) <= 100),
  add column phone text check (char_length(phone) <= 32),
  add column phone_visible boolean not null default false;

-- Yangi manzilga tasdiqlash xati ham bir manzilga tez-tez yuborilmasin
alter table auth_mail_cooldown drop constraint auth_mail_cooldown_kind_check;
alter table auth_mail_cooldown add constraint auth_mail_cooldown_kind_check check (kind in ('verify', 'reset', 'exists', 'email-change'));

-- Email almashtirish: yangi manzilga bir martalik havola. old_email — so'rov paytidagi manzil (o'shandan beri email
-- o'zgargan bo'lsa havola yaroqsiz). audit_org_id — audit qaysi korxona jurnaliga yoziladi (so'rov paytidagi faol korxona);
-- korxona ma'lumoti emas (foydalanuvchiniki), shuning uchun RLS'siz — ilova faqat user_id/token_hash bo'yicha ishlaydi.
create table email_changes (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references users(id),
  old_email citext not null,
  new_email citext not null,
  token_hash bytea not null unique,
  audit_org_id uuid references organizations(id) on delete set null,
  -- so'rov paytida (parol tekshirilganda) ko'rilgan users.credentials_changed_at: tasdiqlashda o'zgarmagan bo'lishi shart
  credentials_seen timestamptz,
  created_at timestamptz not null default now(),
  expires_at timestamptz not null,
  used_at timestamptz
);
create index email_changes_user on email_changes(user_id, created_at);
grant select, insert, update on email_changes to crm_app;

-- Hisob o'chirilganda profil ma'lumoti ham yo'qoladi (rasm fayli ilova tomonidan o'chiriladi).
create or replace function user_delete_account(p_user uuid) returns void
language plpgsql security definer set search_path = pg_catalog, public as $$
declare v_email text; v_old text; v_org uuid; v_orgs uuid[]; v_anon text := 'deleted-' || replace(p_user::text, '-', '') || '@deleted.invalid';
begin
  if p_user is null or p_user is distinct from app_user_id() then
    raise exception 'user_delete_account: faqat o''z hisobi' using errcode = '42501';
  end if;
  select email::text into v_email from users where id = p_user and status <> 'deleted' for update;
  if not found then raise exception 'user_delete_account: foydalanuvchi topilmadi' using errcode = '22023'; end if;
  if exists (select 1 from memberships m join organizations o on o.id = m.org_id
              where m.user_id = p_user and m.is_owner and o.status = 'active') then
    raise exception 'user_delete_account: korxona egasi' using errcode = '55000';
  end if;
  -- a'zo bo'lgan (hozir yoki avval — jurnalda amali bor) korxonalar; boshqa korxonalar jurnali tegilmaydi
  select array_agg(distinct x) into v_orgs from (
    select m.org_id as x from memberships m where m.user_id = p_user
    union select a.org_id from audit_log a where a.actor_user_id = p_user) q;
  for v_org in select m.org_id from memberships m where m.user_id = p_user loop
    perform set_config('app.org_id', v_org::text, true);
    perform set_config('app.user_id', p_user::text, true);
    delete from chat_members where org_id = v_org and user_id = p_user;
    perform audit_append('member.account_deleted', 'user', p_user::text, '{}'::jsonb, null);
  end loop;
  perform set_config('app.org_id', '', true);
  delete from memberships where user_id = p_user;
  delete from notifications where user_id = p_user;
  delete from user_telegram where user_id = p_user;
  delete from telegram_link_codes where user_id = p_user;
  delete from pbx_extensions where user_id = p_user;
  delete from email_tokens where user_id = p_user;
  -- Avvalgi emaillar (almashtirishdan oldingi manzillar) ham taklif va jurnal yozuvlaridan tozalanadi. Hozir boshqa hisobda
  -- band manzil o'tkazib yuboriladi — o'sha odamning taklif va jurnal yozuvlariga tegilmaydi.
  for v_old in select distinct e.old_email::text from email_changes e
                where e.user_id = p_user and lower(e.old_email::text) <> lower(v_email)
                  and not exists (select 1 from users o where o.email = e.old_email and o.id <> p_user) loop
    delete from invites where email = v_old::citext and accepted_at is null;
    perform audit_anonymize_user(p_user, v_old, v_anon, v_orgs);
  end loop;
  delete from email_changes where user_id = p_user;
  delete from recovery_codes where user_id = p_user;
  delete from invites where email = v_email::citext and accepted_at is null;
  update api_keys set revoked_at = coalesce(revoked_at, now()) where created_by = p_user;
  update sessions set revoked_at = coalesce(revoked_at, now()) where user_id = p_user;
  update users set email = v_anon, name = 'O''chirilgan foydalanuvchi', password_hash = '!deleted', status = 'deleted',
         email_verified_at = null, totp_secret_enc = null, totp_enabled = false, failed_logins = 0, locked_until = null,
         avatar_key = null, avatar_type = null, avatar_updated_at = null, about = null
   where id = p_user;
  perform audit_anonymize_user(p_user, v_email, v_anon, v_orgs);
end $$;
