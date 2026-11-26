-- Oylik savdo rejasi (hisobotlardagi "reja" ustuni). Korxona bo'yicha bitta summa / oy.
create table sales_targets (
  org_id uuid not null references organizations(id),
  year int not null check (year between 2000 and 2100),
  month int not null check (month between 1 and 12),
  amount numeric(18,2) not null check (amount >= 0),
  updated_by uuid references users(id),
  updated_at timestamptz not null default now(),
  primary key (org_id, year, month)
);
alter table sales_targets enable row level security; alter table sales_targets force row level security;
create policy tenant_isolation on sales_targets using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update, delete on sales_targets to crm_app;
