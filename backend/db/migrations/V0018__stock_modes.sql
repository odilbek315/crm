-- Ombor rejimlari (sozlanadigan, hardcode emas):
--   off      — avvalgi xatti-harakat: qoldiq oddiy raqam, faktura unga tegmaydi (mavjud korxonalar shu rejimda qoladi)
--   crm      — qoldiq CRM'da yuritiladi, faktura (chiqarilganda yoki to'langanda) qoldiqni kamaytiradi
--   external — qoldiq tashqi tizimdan (ERP/ombor dasturi) keladi; CRM qo'lda o'zgartirmaydi
-- Siyosat effective_from bilan yoziladi (tarix saqlanadi), har bir faktura yaratilgan paytdagi siyosat nusxasini oladi.

-- 1) Qoldiq kasr miqdorni ham ko'tarsin (faktura miqdori numeric(18,3))
alter table products alter column stock type numeric(18,3);

-- 2) Siyosatlar tarixi
create table stock_policies (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  mode text not null check (mode in ('off','crm','external')),
  trigger_on text not null default 'issue' check (trigger_on in ('issue','payment')),
  allow_negative boolean not null default false,
  effective_from timestamptz not null default now(),
  created_by uuid references users(id),
  created_at timestamptz not null default now()
);
create index stock_policies_org on stock_policies(org_id, effective_from desc, created_at desc);
alter table stock_policies enable row level security; alter table stock_policies force row level security;
create policy tenant_isolation on stock_policies using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on stock_policies to current_user using (true) with check (true);
grant select, insert on stock_policies to crm_app;

-- Mavjud korxonalar: avvalgi xatti-harakat (off). Yangi korxonalar: crm (quyidagi trigger).
insert into stock_policies(org_id, mode, effective_from) select id, 'off', '-infinity' from organizations;

create function stock_policy_default() returns trigger language plpgsql security definer set search_path = public, pg_temp as $$
begin
  insert into stock_policies(org_id, mode, trigger_on, allow_negative, effective_from) values (NEW.id, 'crm', 'issue', false, '-infinity');
  return NEW;
end $$;
create trigger organizations_stock_policy after insert on organizations for each row execute function stock_policy_default();

-- Berilgan paytdagi amaldagi siyosat
create function stock_policy_at(p_org uuid, p_at timestamptz) returns jsonb language sql stable as $$
  select coalesce(
    (select jsonb_build_object('mode', mode, 'trigger', trigger_on, 'allowNegative', allow_negative, 'effectiveFrom', effective_from)
       from stock_policies where org_id = p_org and effective_from <= p_at
      order by effective_from desc, created_at desc limit 1),
    '{"mode":"off","trigger":"issue","allowNegative":false}'::jsonb)
$$;
grant execute on function stock_policy_at(uuid, timestamptz) to crm_app;

-- 3) Faktura: siyosat nusxasi va qoldiq qachon ko'chirilgani (idempotentlik)
alter table invoices add column stock_policy jsonb, add column stock_applied_at timestamptz;

-- 4) Qoldiq harakatlari jurnali (faqat qo'shiladi)
create table stock_movements (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  product_id uuid not null,
  delta numeric(18,3) not null,
  balance numeric(18,3) not null,
  reason text not null check (reason in ('initial','adjustment','invoice','invoice_cancel','external_sync')),
  ref_id uuid,
  user_id uuid,
  created_at timestamptz not null default now(),
  foreign key (product_id, org_id) references products(id, org_id)
);
create index stock_movements_product on stock_movements(org_id, product_id, created_at desc);
alter table stock_movements enable row level security; alter table stock_movements force row level security;
create policy tenant_isolation on stock_movements using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on stock_movements to current_user using (true) with check (true);
grant select, insert on stock_movements to crm_app;

-- Qoldiq har qanday yo'l bilan o'zgarsa — jurnalga yoziladi. Sabab tranzaksiya sozlamasidan (app.stock_reason), bo'lmasa qo'lda tuzatish.
create function products_stock_guard() returns trigger language plpgsql as $$
declare reason text := nullif(current_setting('app.stock_reason', true), '');
begin
  if TG_OP = 'UPDATE' and NEW.stock = OLD.stock then return NEW; end if;
  if TG_OP = 'INSERT' and NEW.stock = 0 then return NEW; end if;
  if coalesce(reason, 'adjustment') in ('adjustment','initial')
     and stock_policy_at(NEW.org_id, now())->>'mode' = 'external' then
    raise exception 'Qoldiq tashqi ombor tizimidan olinadi — qo''lda o''zgartirib bo''lmaydi';
  end if;
  return NEW;
end $$;
create trigger products_stock_guard_trg before insert or update of stock on products for each row execute function products_stock_guard();

create function products_stock_log() returns trigger language plpgsql as $$
declare reason text := nullif(current_setting('app.stock_reason', true), '');
        d numeric(18,3) := NEW.stock - case when TG_OP = 'INSERT' then 0 else OLD.stock end;
begin
  if d = 0 then return null; end if;
  insert into stock_movements(org_id, product_id, delta, balance, reason, ref_id, user_id)
  values (NEW.org_id, NEW.id, d, NEW.stock,
          coalesce(reason, case when TG_OP = 'INSERT' then 'initial' else 'adjustment' end),
          nullif(current_setting('app.stock_ref', true), '')::uuid,
          nullif(current_setting('app.user_id', true), '')::uuid);
  return null;
end $$;
create trigger products_stock_log_trg after insert or update of stock on products for each row execute function products_stock_log();

-- 5) Faktura bo'yicha qoldiqni ko'chirish. p_dir = -1 chiqim, +1 qaytarish. Yetmasa (va manfiyga ruxsat bo'lmasa) xato.
create function invoice_stock_move(p_inv uuid, p_dir int, p_allow_negative boolean) returns void language plpgsql as $$
declare r record; cur numeric;
begin
  perform set_config('app.stock_reason', case when p_dir < 0 then 'invoice' else 'invoice_cancel' end, true);
  perform set_config('app.stock_ref', p_inv::text, true);
  for r in select it.product_id, sum(it.quantity) as q from invoice_items it
            where it.invoice_id = p_inv and it.product_id is not null group by it.product_id order by it.product_id loop
    update products p set stock = p.stock + p_dir * r.q, updated_at = now(), row_version = p.row_version + 1
     where p.id = r.product_id and (p_dir > 0 or p_allow_negative or p.stock >= r.q);
    if not found then
      select stock into cur from products where id = r.product_id;
      raise exception 'Omborda yetarli emas: % (qoldiq %, kerak %)',
        (select name from products where id = r.product_id), trim_scale(coalesce(cur, 0)), trim_scale(r.q)
        using errcode = 'P0001', hint = 'insufficient_stock';
    end if;
  end loop;
  perform set_config('app.stock_reason', '', true);
  perform set_config('app.stock_ref', '', true);
end $$;
grant execute on function invoice_stock_move(uuid, int, boolean) to crm_app;

-- Bekor qilingan (o'chirilgan) faktura qoldiqni qaytaradi — qaysi yo'l bilan o'chirilishidan qat'i nazar
create function invoices_stock_restore() returns trigger language plpgsql as $$
begin
  if OLD.deleted_at is null and NEW.deleted_at is not null and OLD.stock_applied_at is not null then
    perform invoice_stock_move(NEW.id, 1, true);
    NEW.stock_applied_at := null;
  end if;
  return NEW;
end $$;
create trigger invoices_stock_restore_trg before update of deleted_at on invoices for each row execute function invoices_stock_restore();
