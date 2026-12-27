-- Sotuvchi o'z tasdiqlash so'rovini yaratadi (approvals.write, own), lekin ko'ra olmas edi: Tasdiqlar sahifasi "ruxsat yo'q" berardi.
-- O'z so'rovlarini ko'rish huquqi qo'shiladi; tasdiqlash (approvals.decide) berilmaydi.
insert into role_permissions(role_id, permission, scope)
values ('00000000-0000-0000-0000-0000000000a4', 'approvals.read', 'own')
on conflict (role_id, permission) do nothing;
