-- Parol almashtirilgan payt: parol tekshirilgandan keyin (lekin sessiya yozilishidan oldin) parol almashsa, eski parol yoki
-- eski refresh token bilan boshlangan kirish yangi sessiya ololmaydi (sessiya yaratish users qatorini FOR SHARE bilan o'qiydi).
alter table users add column credentials_changed_at timestamptz;
