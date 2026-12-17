-- Webhooklar tarifga bog'liq ("api" imkoniyati): tarif tushsa hodisalar navbatga qo'yilmaydi va kutayotganlari
-- yuborilmaydi (sababi yozib "failed" qilinadi); tarif qayta ko'tarilsa — webhooklar o'zi yana ishlaydi (sozlamalari saqlanadi).

create or replace function webhook_enqueue(p_org uuid, p_event text, p_data jsonb) returns void
language sql security definer set search_path = public, pg_temp as $$
  insert into webhook_deliveries(org_id, webhook_id, event, payload)
  select w.org_id, w.id, p_event,
         jsonb_build_object('id', gen_random_uuid(), 'event', p_event, 'occurredAt', now(), 'orgId', p_org, 'data', p_data)
    from webhooks w where w.org_id = p_org and w.enabled and p_event = any(w.events)
     and coalesce((org_plan(p_org)->'features') ? 'api', false)
$$;
revoke all on function webhook_enqueue(uuid, text, jsonb) from public;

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
    select d.id from webhook_deliveries d join webhooks w on w.id = d.webhook_id and w.enabled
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
