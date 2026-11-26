-- 1) QQS: har fakturada o'sha paytdagi rejim va stavka saqlanadi (sozlama keyin o'zgarsa eski hujjat o'zgarmaydi).
--    amount = to'lanadigan jami summa (QQS bilan).
alter table invoices
  add column vat_mode text not null default 'none' check (vat_mode in ('none','included','added')),
  add column vat_rate numeric(5,2) not null default 0 check (vat_rate between 0 and 100),
  add column vat_amount numeric(19,4) not null default 0 check (vat_amount >= 0);

-- 2) O'tgan kun kursi o'zgartirilmaydi; to'langan faktura va yopilgan bitimda kurs hujjatning o'zida saqlanadi.
alter table exchange_rates add column source text not null default 'manual' check (source in ('manual','cbu'));
alter table invoices add column fx_rate numeric(28,12), add column fx_base text;
alter table deals    add column fx_rate numeric(28,12), add column fx_base text;

create function exchange_rates_freeze() returns trigger language plpgsql as $$
begin
  if OLD.rate_date < (now() at time zone 'Asia/Tashkent')::date and (TG_OP = 'DELETE' or NEW.rate <> OLD.rate) then
    raise exception 'O''tgan kun kursi o''zgartirilmaydi';
  end if;
  return case when TG_OP = 'DELETE' then OLD else NEW end;
end $$;
create trigger exchange_rates_freeze_trg before update or delete on exchange_rates for each row execute function exchange_rates_freeze();

-- Kurs hodisa kunida (to'lov / yopilish) muzlatiladi. Kurs hali yo'q bo'lsa bo'sh qoladi va kiritilganda to'ladi.
create function fx_snapshot() returns trigger language plpgsql as $$
declare j jsonb := to_jsonb(NEW); o jsonb; done_at timestamptz; col text; base text;
begin
  if TG_TABLE_NAME = 'invoices' then
    col := 'paid_at';
    if j->>'status' = 'Paid' then done_at := coalesce((j->>col)::timestamptz, now()); end if;
  else
    col := 'closed_at';
    if j->>'outcome' <> 'open' then done_at := coalesce((j->>col)::timestamptz, now()); end if;
  end if;
  if done_at is null then NEW.fx_rate := null; NEW.fx_base := null; return NEW; end if;
  if TG_OP = 'UPDATE' then
    o := to_jsonb(OLD);
    if OLD.fx_rate is not null and OLD.currency = NEW.currency and o->>col is not distinct from j->>col then
      NEW.fx_rate := OLD.fx_rate; NEW.fx_base := OLD.fx_base; return NEW;
    end if;
  end if;
  base := coalesce((select settings->>'currency' from organizations where id = NEW.org_id), 'USD');
  NEW.fx_rate := fx_rate(NEW.currency, base, (done_at at time zone 'Asia/Tashkent')::date);
  NEW.fx_base := case when NEW.fx_rate is not null then base end;
  return NEW;
end $$;
-- Nomlar "zz_": bosqich sinxronizatsiyasi va yaxlitlash triggerlaridan KEYIN ishlashi kerak.
create trigger zz_fx_snapshot before insert or update on invoices for each row execute function fx_snapshot();
create trigger zz_fx_snapshot before insert or update on deals    for each row execute function fx_snapshot();

create function exchange_rates_fill() returns trigger language plpgsql as $$
begin
  update invoices set fx_rate = null where org_id = app_org_id() and status = 'Paid' and fx_rate is null;
  update deals    set fx_rate = null where org_id = app_org_id() and outcome <> 'open' and fx_rate is null;
  return null;
end $$;
create trigger exchange_rates_fill_trg after insert on exchange_rates for each statement execute function exchange_rates_fill();

-- Muzlatilgan kurs bilan asosiy valyutaga; asosiy valyuta keyin almashgan bo'lsa, o'sha kundagi kurs bilan davom ettiriladi.
create function to_base_fixed(p_amount numeric, p_currency text, p_rate numeric, p_rate_base text, p_date date) returns numeric
language sql stable as $$
  select case
    when p_rate is null then to_base(p_amount, p_currency, p_date)
    else round(p_amount * p_rate * fx_rate(p_rate_base, org_base_currency(), p_date), currency_digits(org_base_currency()))
  end
$$;
grant execute on function to_base_fixed(numeric, text, numeric, text, date) to crm_app;

-- Muzlatilgan kurs ustunlari o'zgarishlar tarixiga yozilmaydi (xizmat ma'lumoti)
create or replace function track_changes() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
declare
  o jsonb; n jsonb; diff jsonb := '{}'::jsonb; k text; act text;
  skip text[] := array['id','org_id','created_at','updated_at','row_version','deleted_at','owner_user_id',
                       'stage_id','pipeline_id','stage','outcome','closed_at','lost_reason_id','lost_note','fx_rate','fx_base'];
  actor uuid := nullif(current_setting('app.user_id', true), '')::uuid;
begin
  if TG_OP = 'INSERT' then
    insert into record_changes(org_id, entity, entity_id, action, actor_user_id) values (NEW.org_id, TG_TABLE_NAME, NEW.id, 'create', actor);
    return NEW;
  end if;
  o := to_jsonb(OLD); n := to_jsonb(NEW);
  if o->'deleted_at' = 'null'::jsonb and n->'deleted_at' <> 'null'::jsonb then act := 'delete';
  elsif o->'deleted_at' <> 'null'::jsonb and n->'deleted_at' = 'null'::jsonb then act := 'restore';
  else act := 'update'; end if;
  for k in select jsonb_object_keys(n) loop
    if k = any(skip) then continue; end if;
    if o->k is distinct from n->k then
      diff := diff || jsonb_build_object(k, jsonb_build_object('old', o->k, 'new', n->k));
    end if;
  end loop;
  -- Egasi o'zgarishi ham muhim
  if o->'owner_user_id' is distinct from n->'owner_user_id' then
    diff := diff || jsonb_build_object('owner_user_id', jsonb_build_object('old', o->'owner_user_id', 'new', n->'owner_user_id'));
  end if;
  if act <> 'update' or diff <> '{}'::jsonb then
    insert into record_changes(org_id, entity, entity_id, action, actor_user_id, changes)
    values (NEW.org_id, TG_TABLE_NAME, NEW.id, act, actor, nullif(diff, '{}'::jsonb));
  end if;
  return NEW;
end $$;
