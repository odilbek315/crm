-- V0030 davomi: o'chirilishi kutilayotgan korxonaning navbatdagi ishlari ham olinmaydi
-- (webhook yetkazish, Telegram xabarnomasi, avtomatika hodisalari). Qatorlar o'chirilmaydi — bekor qilinsa davom etadi,
-- tozalashda (purge) korxona bilan birga o'chadi.

create or replace function claim_webhook_deliveries(p_limit int)
returns table(id uuid, org_id uuid, webhook_id uuid, url text, secret_enc bytea, event text, payload jsonb, attempts int)
language sql security definer set search_path = public, pg_temp as $$
  with due as (
    select distinct d.org_id from webhook_deliveries d where d.status = 'pending' and d.next_attempt_at <= now()
  ), off as (
    select due.org_id from due where not coalesce((org_plan(due.org_id)->'features') ? 'api', false)
  ), paused as (
    update webhook_deliveries d set status = 'failed', claimed_at = null,
           last_error = 'Tarifda webhooklar yo''q — yuborilmadi (tarif ko''tarilsa yangi hodisalar yana yuboriladi)'
     where d.status = 'pending' and d.org_id in (select off.org_id from off)
    returning d.id
  ), picked as (
    select d.id from webhook_deliveries d
      join webhooks w on w.id = d.webhook_id and w.enabled
      join organizations o on o.id = d.org_id and o.status = 'active'
     where d.status = 'pending' and d.next_attempt_at <= now()
       and d.org_id not in (select off.org_id from off)
       and (d.claimed_at is null or d.claimed_at < now() - interval '2 minutes')
     order by d.next_attempt_at limit p_limit
     for update of d skip locked
  ), claimed as (
    update webhook_deliveries d set claimed_at = now(), attempts = d.attempts + 1 from picked p where d.id = p.id returning d.*
  )
  select c.id, c.org_id, c.webhook_id, w.url, w.secret_enc, c.event, c.payload, c.attempts
    from claimed c join webhooks w on w.id = c.webhook_id  -- "paused" CTE o'qilmasa ham bajariladi (PostgreSQL qoidasi)
$$;
revoke all on function claim_webhook_deliveries(int) from public;
grant execute on function claim_webhook_deliveries(int) to crm_app;

create or replace function claim_notification_telegram(p_limit int)
returns table(id uuid, org_id uuid, owner_user_id uuid, chat_id bigint, kind text, entity text, entity_id uuid, title text, actor_name text)
language sql security definer set search_path = public, pg_temp as $$
  with picked as (
    select n.id from notifications n
      join organizations o on o.id = n.org_id and o.status = 'active'
      join user_telegram t on t.org_id = n.org_id and t.user_id = n.user_id
      join memberships m on m.org_id = n.org_id and m.user_id = n.user_id and m.status = 'active'
      join integrations i on i.org_id = n.org_id and i.provider = 'telegram_bot' and i.enabled
     where n.tg_sent_at is null and n.read_at is null and n.tg_attempts < 3 and n.created_at > now() - interval '1 day'
       and (n.tg_claimed_at is null or n.tg_claimed_at < now() - interval '5 minutes')
     order by n.created_at limit p_limit
     for update of n skip locked
  ), claimed as (
    update notifications n set tg_claimed_at = now(), tg_attempts = n.tg_attempts + 1 from picked p where n.id = p.id returning n.*
  )
  select c.id, c.org_id, (select m.user_id from memberships m where m.org_id = c.org_id and m.is_owner limit 1),
         t.chat_id, c.kind, c.entity, c.entity_id, c.title, a.name
    from claimed c join user_telegram t on t.org_id = c.org_id and t.user_id = c.user_id
    left join users a on a.id = c.actor_user_id
$$;
revoke all on function claim_notification_telegram(int) from public;
grant execute on function claim_notification_telegram(int) to crm_app;

create or replace function claim_automation_events(p_limit int)
returns table(id bigint, org_id uuid, event text, entity text, entity_id uuid, payload jsonb)
language sql security definer set search_path = public, pg_temp as $$
  with picked as (
    select e.id from automation_events e
      join organizations o on o.id = e.org_id and o.status = 'active'
     where e.processed_at is null and e.attempts < 3 and (e.claimed_at is null or e.claimed_at < now() - interval '5 minutes')
     order by e.id limit p_limit for update of e skip locked
  )
  update automation_events e set claimed_at = now(), attempts = e.attempts + 1 from picked p where e.id = p.id
  returning e.id, e.org_id, e.event, e.entity, e.entity_id, e.payload
$$;
revoke all on function claim_automation_events(int) from public;
grant execute on function claim_automation_events(int) to crm_app;
