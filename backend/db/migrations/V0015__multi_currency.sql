-- Ko'p valyuta: har pul yozuvida o'z valyutasi, sanali kurs jadvali, hisobotlarda asosiy valyutaga o'girish.
-- Asosiy valyuta = organizations.settings->>'currency' (bo'lmasa USD).

create table exchange_rates (
  org_id uuid not null references organizations(id),
  base_currency text not null check (base_currency ~ '^[A-Z]{3}$'),
  currency text not null check (currency ~ '^[A-Z]{3}$'),
  rate_date date not null,
  rate numeric(28,12) not null check (rate > 0),   -- 1 birlik `currency` = `rate` birlik `base_currency`
  updated_by uuid references users(id),
  updated_at timestamptz not null default now(),
  primary key (org_id, base_currency, currency, rate_date),
  check (currency <> base_currency)
);
alter table exchange_rates enable row level security; alter table exchange_rates force row level security;
create policy tenant_isolation on exchange_rates using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update, delete on exchange_rates to crm_app;

-- ISO 4217 bo'yicha kasr xonalari soni
create function currency_digits(c text) returns int language sql immutable as $$
  select case
    when c in ('BIF','CLP','DJF','GNF','ISK','JPY','KMF','KRW','PYG','RWF','UGX','UYI','VND','VUV','XAF','XOF','XPF') then 0
    when c in ('BHD','IQD','JOD','KWD','LYD','OMR','TND') then 3
    when c in ('CLF','UYW') then 4
    else 2 end
$$;

create function org_base_currency() returns text language sql stable as $$
  select coalesce((select settings->>'currency' from organizations where id = app_org_id()), 'USD')
$$;

-- p_date sanasidagi kurs: avval shu sanagacha bo'lgan oxirgisi (to'g'ri, keyin teskari juftlik),
-- bo'lmasa eng birinchi kiritilgani. Kurs umuman yo'q bo'lsa NULL (summa yig'indiga qo'shilmaydi).
create function fx_rate(p_from text, p_to text, p_date date) returns numeric language sql stable as $$
  select case when p_from = p_to then 1::numeric else coalesce(
    (select rate from exchange_rates where currency = p_from and base_currency = p_to and rate_date <= p_date order by rate_date desc limit 1),
    (select 1 / rate from exchange_rates where currency = p_to and base_currency = p_from and rate_date <= p_date order by rate_date desc limit 1),
    (select rate from exchange_rates where currency = p_from and base_currency = p_to order by rate_date limit 1),
    (select 1 / rate from exchange_rates where currency = p_to and base_currency = p_from order by rate_date limit 1)
  ) end
$$;

create function to_base(p_amount numeric, p_currency text, p_date date) returns numeric language sql stable as $$
  select round(p_amount * fx_rate(p_currency, org_base_currency(), p_date), currency_digits(org_base_currency()))
$$;
grant execute on function currency_digits(text), org_base_currency(), fx_rate(text, text, date), to_base(numeric, text, date) to crm_app;

-- 3-4 kasr xonali valyutalar uchun aniqlik
alter table customers     alter column value type numeric(19,4);
alter table deals         alter column value type numeric(19,4);
alter table products      alter column price type numeric(19,4), alter column cost type numeric(19,4);
alter table invoices      alter column amount type numeric(19,4);
alter table invoice_items alter column unit_price type numeric(19,4);
alter table approvals     alter column amount type numeric(19,4);
alter table sales_targets alter column amount type numeric(19,4);

alter table customers     add column currency text check (currency ~ '^[A-Z]{3}$');
alter table deals         add column currency text check (currency ~ '^[A-Z]{3}$');
alter table products      add column currency text check (currency ~ '^[A-Z]{3}$');
alter table invoices      add column currency text check (currency ~ '^[A-Z]{3}$');
alter table approvals     add column currency text check (currency ~ '^[A-Z]{3}$');
alter table sales_targets add column currency text check (currency ~ '^[A-Z]{3}$');

-- Mavjud yozuvlar shu paytgacha korxona valyutasida ko'rsatilgan. Tarix/bildirishnoma triggerlari ishlamasligi kerak.
do $$
declare t text;
begin
  foreach t in array array['customers','deals','products','invoices','approvals','sales_targets'] loop
    execute format('alter table %I disable trigger user', t);
    execute format('update %I x set currency = coalesce(o.settings->>''currency'', ''USD'') from organizations o where o.id = x.org_id', t);
    execute format('alter table %I enable trigger user', t);
    execute format('alter table %I alter column currency set not null', t);
  end loop;
end $$;

-- Valyuta berilmasa asosiy valyuta; summalar valyuta kasr xonasigacha yaxlitlanadi.
create function money_defaults() returns trigger language plpgsql as $$
declare j jsonb; col text; d int;
begin
  if NEW.currency is null then
    NEW.currency := coalesce((select settings->>'currency' from organizations where id = NEW.org_id), 'USD');
  end if;
  d := currency_digits(NEW.currency);
  j := to_jsonb(NEW);
  foreach col in array TG_ARGV loop
    NEW := jsonb_populate_record(NEW, jsonb_build_object(col, round((j->>col)::numeric, d)));
  end loop;
  return NEW;
end $$;
create trigger money_defaults_trg before insert or update on customers     for each row execute function money_defaults('value');
create trigger money_defaults_trg before insert or update on deals         for each row execute function money_defaults('value');
create trigger money_defaults_trg before insert or update on products      for each row execute function money_defaults('price','cost');
create trigger money_defaults_trg before insert or update on invoices      for each row execute function money_defaults('amount');
create trigger money_defaults_trg before insert or update on approvals     for each row execute function money_defaults('amount');
create trigger money_defaults_trg before insert or update on sales_targets for each row execute function money_defaults('amount');
