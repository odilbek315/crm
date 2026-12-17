-- Elektron hisob-faktura (Soliq e-faktura: Didox, Faktura.uz va h.k.) uchun rekvizitlar va holat.
-- Provayderga yuborish adapteri kalit va API hujjatlari bilan ulanadi; ungacha — tekshiruv, JSON eksport va qo'lda holat.

-- Mijoz rekvizitlari: yuridik shaxs STIR (9 raqam) yoki jismoniy shaxs JSHSHIR (14 raqam)
alter table customers
  add column tin text check (tin is null or tin ~ '^[0-9]{9}$'),
  add column pinfl text check (pinfl is null or pinfl ~ '^[0-9]{14}$'),
  add column legal_name text check (legal_name is null or length(legal_name) <= 300),
  add column legal_address text check (legal_address is null or length(legal_address) <= 500),
  add column bank_account text check (bank_account is null or bank_account ~ '^[0-9]{20}$'),
  add column bank_mfo text check (bank_mfo is null or bank_mfo ~ '^[0-9]{5}$'),
  add column vat_reg_code text check (vat_reg_code is null or vat_reg_code ~ '^[0-9]{12}$');

-- Mahsulot: MXIK (IKPU, 17 raqam) va o'lchov birligi (qadoq) kodi — e-fakturada majburiy
alter table products
  add column mxik_code text check (mxik_code is null or mxik_code ~ '^[0-9]{17}$'),
  add column package_code text check (package_code is null or package_code ~ '^[0-9]{1,20}$'),
  add column unit_name text check (unit_name is null or length(unit_name) <= 50);

-- Korxona (sotuvchi) rekvizitlari
create table org_requisites (
  org_id uuid primary key references organizations(id),
  tin text check (tin is null or tin ~ '^[0-9]{9}$'),
  legal_name text check (legal_name is null or length(legal_name) <= 300),
  legal_address text check (legal_address is null or length(legal_address) <= 500),
  bank_account text check (bank_account is null or bank_account ~ '^[0-9]{20}$'),
  bank_mfo text check (bank_mfo is null or bank_mfo ~ '^[0-9]{5}$'),
  vat_reg_code text check (vat_reg_code is null or vat_reg_code ~ '^[0-9]{12}$'),
  director text check (director is null or length(director) <= 200),
  accountant text check (accountant is null or length(accountant) <= 200),
  updated_at timestamptz not null default now()
);
alter table org_requisites enable row level security; alter table org_requisites force row level security;
create policy tenant_isolation on org_requisites using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on org_requisites to current_user using (true) with check (true);
grant select, insert, update on org_requisites to crm_app;

-- Faktura bo'yicha e-faktura holati. payload — yuborilgan paytdagi nusxa (keyin faktura o'zgarsa ham saqlanadi).
create table invoice_einvoices (
  invoice_id uuid primary key references invoices(id),
  org_id uuid not null references organizations(id),
  provider text not null check (provider in ('manual', 'didox', 'faktura_uz')),
  status text not null check (status in ('draft', 'sent', 'signed', 'rejected', 'cancelled')),
  doc_number text not null check (length(doc_number) between 1 and 50),
  doc_date date not null,
  contract_number text check (contract_number is null or length(contract_number) <= 50),
  contract_date date,
  external_id text check (external_id is null or length(external_id) <= 100),
  payload jsonb not null,
  note text check (note is null or length(note) <= 1000),
  created_by uuid not null references users(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
create unique index invoice_einvoices_number on invoice_einvoices(org_id, doc_number) where status <> 'cancelled';
alter table invoice_einvoices enable row level security; alter table invoice_einvoices force row level security;
create policy tenant_isolation on invoice_einvoices using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy owner_all on invoice_einvoices to current_user using (true) with check (true);
grant select, insert, update on invoice_einvoices to crm_app;
