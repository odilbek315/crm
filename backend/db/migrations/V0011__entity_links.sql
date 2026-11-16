-- Vazifa va hujjatlarni mijoz/bitimga bog'lash (bir korxona ichida: composite FK)
alter table tasks
  add column customer_id uuid, add column deal_id uuid,
  add foreign key (customer_id, org_id) references customers(id, org_id),
  add foreign key (deal_id, org_id) references deals(id, org_id);
alter table documents
  add column customer_id uuid, add column deal_id uuid,
  add foreign key (customer_id, org_id) references customers(id, org_id),
  add foreign key (deal_id, org_id) references deals(id, org_id);
create index tasks_customer on tasks(org_id, customer_id) where deleted_at is null;
create index tasks_deal on tasks(org_id, deal_id) where deleted_at is null;
create index documents_customer on documents(org_id, customer_id) where deleted_at is null;
create index documents_deal on documents(org_id, deal_id) where deleted_at is null;
