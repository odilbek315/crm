-- Bildirishnomalarni email orqali yuborish: navbat shu jadvalning o'zida (emailed_at bo'sh = hali yuborilmagan).

-- FORCE RLS jadval egasiga ham tegishli: definer funksiyalar (trigger, email navbati) superuser bo'lmagan migrator bilan ham ishlashi uchun.
create policy owner_all on notifications to current_user using (true) with check (true);

alter table notifications
  add column email_claimed_at timestamptz,
  add column email_attempts int not null default 0,
  add column emailed_at timestamptz;
update notifications set emailed_at = now();  -- eski yozuvlar ommaviy yuborilmasin
create index notifications_email_pending on notifications(created_at) where emailed_at is null and read_at is null;

-- Fon jarayoni barcha korxonalardan navbat oladi; RLS'ni faqat shu ikki funksiya orqali chetlab o'tadi.
-- Yuborilmaydi: o'qib bo'lingan, 1 kundan eski, 3 marta urinilgan, a'zoligi yo'q yoki korxonada email o'chirilgan.
create function claim_notification_emails(p_limit int)
returns table(id uuid, email text, user_name text, kind text, entity text, entity_id uuid, title text, org_name text, actor_name text)
language sql security definer set search_path = public, pg_temp as $$
  with picked as (
    select n.id from notifications n
      join organizations o on o.id = n.org_id
      join users u on u.id = n.user_id and u.status = 'active'
      join memberships m on m.org_id = n.org_id and m.user_id = n.user_id and m.status = 'active'
     where n.emailed_at is null and n.read_at is null and n.email_attempts < 3
       and n.created_at > now() - interval '1 day'
       and (n.email_claimed_at is null or n.email_claimed_at < now() - interval '5 minutes')
       and coalesce((o.settings->>'notification_emails')::boolean, true)
     order by n.created_at
     limit p_limit
     for update of n skip locked
  ), claimed as (
    update notifications n set email_claimed_at = now(), email_attempts = n.email_attempts + 1
      from picked p where n.id = p.id
    returning n.*
  )
  select c.id, u.email::text, u.name, c.kind, c.entity, c.entity_id, c.title, o.name, a.name
    from claimed c
    join users u on u.id = c.user_id
    join organizations o on o.id = c.org_id
    left join users a on a.id = c.actor_user_id
$$;

create function mark_notification_emailed(p_id uuid) returns void
language sql security definer set search_path = public, pg_temp as
$$ update notifications set emailed_at = now() where id = p_id $$;

revoke all on function claim_notification_emails(int), mark_notification_emailed(uuid) from public;
grant execute on function claim_notification_emails(int), mark_notification_emailed(uuid) to crm_app;
