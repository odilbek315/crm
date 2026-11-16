-- Asosiy domen jadvallari. Hammasida: org_id (RLS), owner_user_id/team_id (ko'lam), row_version (optimistik qulf), yumshoq o'chirish.

create table customers (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  name text not null,
  email citext not null,
  phone text,
  company text,
  status text not null default 'Active',
  value numeric(18,2) not null default 0 check (value >= 0)
);
create index customers_org_created on customers(org_id, created_at desc, id desc) where deleted_at is null;
create index customers_owner on customers(owner_user_id) where deleted_at is null;
create index customers_team on customers(team_id) where deleted_at is null;
create unique index customers_email on customers(org_id, email) where deleted_at is null;
alter table customers enable row level security; alter table customers force row level security;
create policy tenant_isolation on customers using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on customers to crm_app;

create table leads (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  name text not null,
  email citext not null,
  company text,
  source text,
  status text not null default 'New',
  score int not null default 0 check (score between 0 and 100)
);
create index leads_org_created on leads(org_id, created_at desc, id desc) where deleted_at is null;
create index leads_owner on leads(owner_user_id) where deleted_at is null;
create index leads_team on leads(team_id) where deleted_at is null;
create index leads_email on leads(org_id, email);
alter table leads enable row level security; alter table leads force row level security;
create policy tenant_isolation on leads using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on leads to crm_app;

create table deals (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  title text not null,
  value numeric(18,2) not null default 0 check (value >= 0),
  stage text not null default 'Prospecting',
  expected_close date,
  customer_id uuid,
  foreign key (customer_id, org_id) references customers(id, org_id)
);
create index deals_org_created on deals(org_id, created_at desc, id desc) where deleted_at is null;
create index deals_owner on deals(owner_user_id) where deleted_at is null;
create index deals_team on deals(team_id) where deleted_at is null;
create index deals_customer on deals(customer_id);
create index deals_stage on deals(org_id, stage);
alter table deals enable row level security; alter table deals force row level security;
create policy tenant_isolation on deals using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on deals to crm_app;

create table tasks (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  title text not null,
  description text,
  status text not null default 'TODO',
  priority text not null default 'MEDIUM',
  due_date timestamptz,
  assignee_user_id uuid references users(id)
);
create index tasks_org_created on tasks(org_id, created_at desc, id desc) where deleted_at is null;
create index tasks_owner on tasks(owner_user_id) where deleted_at is null;
create index tasks_team on tasks(team_id) where deleted_at is null;
create index tasks_assignee on tasks(assignee_user_id) where deleted_at is null;
alter table tasks enable row level security; alter table tasks force row level security;
create policy tenant_isolation on tasks using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on tasks to crm_app;

create table products (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  name text not null,
  sku text not null,
  category text not null,
  price numeric(18,2) not null default 0 check (price >= 0),
  cost numeric(18,2) not null default 0 check (cost >= 0),
  stock int not null default 0,
  status text not null default 'In Stock',
  brand text
);
create index products_org_created on products(org_id, created_at desc, id desc) where deleted_at is null;
create index products_owner on products(owner_user_id) where deleted_at is null;
create index products_team on products(team_id) where deleted_at is null;
create unique index products_sku on products(org_id, sku) where deleted_at is null;
alter table products enable row level security; alter table products force row level security;
create policy tenant_isolation on products using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on products to crm_app;

create table invoices (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  customer_id uuid not null,
  amount numeric(18,2) not null default 0 check (amount >= 0),
  due_date date not null,
  status text not null default 'Unpaid',
  paid_at timestamptz,
  foreign key (customer_id, org_id) references customers(id, org_id)
);
create index invoices_org_created on invoices(org_id, created_at desc, id desc) where deleted_at is null;
create index invoices_owner on invoices(owner_user_id) where deleted_at is null;
create index invoices_team on invoices(team_id) where deleted_at is null;
create index invoices_customer on invoices(customer_id);
alter table invoices enable row level security; alter table invoices force row level security;
create policy tenant_isolation on invoices using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on invoices to crm_app;

create table employees (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  name text not null,
  email citext not null,
  department text,
  role text,
  status text not null default 'Active'
);
create index employees_org_created on employees(org_id, created_at desc, id desc) where deleted_at is null;
create index employees_owner on employees(owner_user_id) where deleted_at is null;
create index employees_team on employees(team_id) where deleted_at is null;
create index employees_email on employees(org_id, email);
alter table employees enable row level security; alter table employees force row level security;
create policy tenant_isolation on employees using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on employees to crm_app;

create table documents (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  title text not null,
  type text not null default 'PDF',
  size bigint not null default 0 check (size >= 0),
  url text,
  status text not null default 'Active'
);
create index documents_org_created on documents(org_id, created_at desc, id desc) where deleted_at is null;
create index documents_owner on documents(owner_user_id) where deleted_at is null;
create index documents_team on documents(team_id) where deleted_at is null;
alter table documents enable row level security; alter table documents force row level security;
create policy tenant_isolation on documents using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on documents to crm_app;

create table approvals (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  owner_user_id uuid references users(id),
  team_id uuid references teams(id),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  deleted_at timestamptz,
  row_version int not null default 1,
  unique (id, org_id),
  title text not null,
  type text not null default 'Expense',
  status text not null default 'Pending',
  amount numeric(18,2) not null default 0 check (amount >= 0),
  decided_by uuid references users(id),
  decided_at timestamptz
);
create index approvals_org_created on approvals(org_id, created_at desc, id desc) where deleted_at is null;
create index approvals_owner on approvals(owner_user_id) where deleted_at is null;
create index approvals_team on approvals(team_id) where deleted_at is null;
alter table approvals enable row level security; alter table approvals force row level security;
create policy tenant_isolation on approvals using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert, update on approvals to crm_app;

-- Bitim bosqichlari tarixi
create table deal_stage_history (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  deal_id uuid not null,
  from_stage text,
  to_stage text not null,
  notes text,
  changed_by uuid references users(id),
  changed_at timestamptz not null default now(),
  foreign key (deal_id, org_id) references deals(id, org_id)
);
create index deal_history_deal on deal_stage_history(deal_id, changed_at desc);

-- Hisob-faktura qatorlari (mahsulot va faktura bir korxonadan bo'lishi bazada kafolatlangan)
create table invoice_items (
  id uuid primary key default gen_random_uuid(),
  org_id uuid not null references organizations(id),
  invoice_id uuid not null,
  product_id uuid,
  description text not null,
  quantity numeric(18,3) not null check (quantity > 0),
  unit_price numeric(18,2) not null check (unit_price >= 0),
  foreign key (invoice_id, org_id) references invoices(id, org_id),
  foreign key (product_id, org_id) references products(id, org_id)
);
create index invoice_items_invoice on invoice_items(invoice_id);

alter table deal_stage_history enable row level security; alter table deal_stage_history force row level security;
alter table invoice_items enable row level security; alter table invoice_items force row level security;
create policy tenant_isolation on deal_stage_history using (org_id = app_org_id()) with check (org_id = app_org_id());
create policy tenant_isolation on invoice_items using (org_id = app_org_id()) with check (org_id = app_org_id());
grant select, insert on deal_stage_history to crm_app;
grant select, insert, update, delete on invoice_items to crm_app;

-- Tasdiqlash so'rovi yaratish ruxsati
insert into permissions(code, description, scoped, owner_only) values ('approvals.write','Tasdiqlash so''rovi yaratish',true,false);
insert into role_permissions(role_id, permission, scope) values
 ('00000000-0000-0000-0000-0000000000a1','approvals.write','org'),
 ('00000000-0000-0000-0000-0000000000a2','approvals.write','org'),
 ('00000000-0000-0000-0000-0000000000a3','approvals.write','team'),
 ('00000000-0000-0000-0000-0000000000a4','approvals.write','own'),
 ('00000000-0000-0000-0000-0000000000a5','approvals.write','org');
