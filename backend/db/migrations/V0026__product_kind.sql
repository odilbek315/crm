-- Mahsulot turi: goods (tovar, qoldiq yuritiladi) yoki service (xizmat — qoldiqsiz, fakturada ombor tekshiruvi yo'q)
alter table products add column kind text not null default 'goods' check (kind in ('goods','service'));

-- Faktura bo'yicha qoldiq ko'chirish faqat tovarlar uchun (V0018 dagi bilan bir xil, xizmatlar chetlatilgan)
create or replace function invoice_stock_move(p_inv uuid, p_dir int, p_allow_negative boolean) returns void language plpgsql as $$
declare r record; cur numeric;
begin
  perform set_config('app.stock_reason', case when p_dir < 0 then 'invoice' else 'invoice_cancel' end, true);
  perform set_config('app.stock_ref', p_inv::text, true);
  for r in select it.product_id, sum(it.quantity) as q from invoice_items it
             join products pr on pr.id = it.product_id and pr.kind = 'goods'
            where it.invoice_id = p_inv group by it.product_id order by it.product_id loop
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
