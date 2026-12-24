-- O'chirilishi kutilayotgan (status <> 'active') korxona tashqi dunyo bilan aloqani to'xtatadi:
-- ommaviy formalar, Telegram/ATS ilgaklari topilmaydi (404), chiquvchi webhooklar navbatga qo'yilmaydi,
-- email xabarnomalar yuborilmaydi. Bekor qilinsa (status yana 'active') hammasi o'zi tiklanadi.

create or replace function web_form_lookup(p_key text)
returns table(form_id uuid, org_id uuid, owner_user_id uuid, source text, fields text[], success_message text, redirect_url text, allowed_origins text[], is_active boolean)
language sql stable security definer set search_path = public, pg_temp as $$
  select f.id, f.org_id, (select m.user_id from memberships m where m.org_id = f.org_id and m.is_owner limit 1),
         f.source, f.fields, f.success_message, f.redirect_url, f.allowed_origins, f.is_active
    from web_forms f join organizations o on o.id = f.org_id and o.status = 'active'
   where f.public_key = p_key
$$;
revoke all on function web_form_lookup(text) from public;
grant execute on function web_form_lookup(text) to crm_app;

create or replace function integration_hook_lookup(p_provider text, p_hook text)
returns table(org_id uuid, owner_user_id uuid, enabled boolean)
language sql stable security definer set search_path = public, pg_temp as $$
  select i.org_id, (select m.user_id from memberships m where m.org_id = i.org_id and m.is_owner limit 1), i.enabled
    from integrations i join organizations o on o.id = i.org_id and o.status = 'active'
   where i.provider = p_provider and i.hook_id = p_hook
$$;
revoke all on function integration_hook_lookup(text, text) from public;
grant execute on function integration_hook_lookup(text, text) to crm_app;

create or replace function webhook_enqueue(p_org uuid, p_event text, p_data jsonb) returns void
language sql security definer set search_path = public, pg_temp as $$
  insert into webhook_deliveries(org_id, webhook_id, event, payload)
  select w.org_id, w.id, p_event,
         jsonb_build_object('id', gen_random_uuid(), 'event', p_event, 'occurredAt', now(), 'orgId', p_org, 'data', p_data)
    from webhooks w join organizations o on o.id = w.org_id and o.status = 'active'
   where w.org_id = p_org and w.enabled and p_event = any(w.events)
     and coalesce((org_plan(p_org)->'features') ? 'api', false)
$$;
revoke all on function webhook_enqueue(uuid, text, jsonb) from public;

create or replace function claim_notification_emails(p_limit int)
returns table(id uuid, email text, user_name text, kind text, entity text, entity_id uuid, title text, org_name text, actor_name text)
language sql security definer set search_path = public, pg_temp as $$
  with picked as (
    select n.id from notifications n
      join organizations o on o.id = n.org_id and o.status = 'active'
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
revoke all on function claim_notification_emails(int) from public;
grant execute on function claim_notification_emails(int) to crm_app;
