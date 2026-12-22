-- Xavfsizlik audit (2026-12-22) tuzatishlari:
--  1) Ommaviy kanaldan (sayt formasi, Telegram, ATS) kelgan lid belgisi: avtomatika SMS'ida hujumchi matni qo'yilmaydi.
--  2) SMS yuborish jurnali: korxona va raqam bo'yicha kunlik chegara (SMS-pumping himoyasi).
--  3) Autentifikatsiya xatlari uchun email bo'yicha sovish vaqti (pochta bombasi himoyasi). Email o'zi emas, xeshi saqlanadi.

alter table leads add column if not exists public_intake boolean not null default false;

create table sms_sends (
  id bigserial primary key,
  org_id uuid not null references organizations(id),
  phone_key text not null,
  rule_id uuid,
  sent_at timestamptz not null default now()
);
create index sms_sends_org_time on sms_sends(org_id, sent_at);
create index sms_sends_phone_time on sms_sends(org_id, phone_key, sent_at);
alter table sms_sends enable row level security; alter table sms_sends force row level security;
create policy tenant_isolation on sms_sends using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on sms_sends to current_user using (true) with check (true);
grant select, insert on sms_sends to crm_app;
grant usage on sequence sms_sends_id_seq to crm_app;

-- Korxonaga bog'liq emas (ro'yxatdan o'tmagan emaillar ham): faqat SECURITY DEFINER funksiya orqali ishlatiladi
create table auth_mail_cooldown (
  email_hash bytea not null,
  kind text not null check (kind in ('verify', 'reset', 'exists')),
  last_sent_at timestamptz not null default now(),
  primary key (email_hash, kind)
);
revoke all on auth_mail_cooldown from public;
alter table auth_mail_cooldown enable row level security; alter table auth_mail_cooldown force row level security;
create policy owner_all on auth_mail_cooldown to current_user using (true) with check (true);

-- true — xat yuborish mumkin (va vaqt belgilandi); false — sovish vaqti tugamagan
create function auth_mail_take(p_hash bytea, p_kind text, p_seconds int) returns boolean
language plpgsql security definer set search_path = public, pg_temp as $$
declare ok boolean;
begin
  delete from auth_mail_cooldown where last_sent_at < now() - interval '1 day';
  insert into auth_mail_cooldown(email_hash, kind, last_sent_at) values (p_hash, p_kind, now())
  on conflict (email_hash, kind) do update set last_sent_at = now()
   where auth_mail_cooldown.last_sent_at < now() - make_interval(secs => p_seconds)
  returning true into ok;
  return coalesce(ok, false);
end $$;
revoke all on function auth_mail_take(bytea, text, int) from public;
grant execute on function auth_mail_take(bytea, text, int) to crm_app;
