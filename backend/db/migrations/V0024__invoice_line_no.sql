-- Faktura qatorlari kiritilgan tartibda (e-fakturada "ordNo"): mavjudlari fizik tartibda raqamlanadi
alter table invoice_items add column line_no bigserial;
grant usage on sequence invoice_items_line_no_seq to crm_app;
