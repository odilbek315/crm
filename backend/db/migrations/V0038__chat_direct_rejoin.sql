-- UAT R1: korxonadan chiqib qayta qo'shilgan a'zo eski shaxsiy suhbatni ocholmas edi.
-- Chiqishda a'zo suhbatlardan o'chiriladi (V0008: qaytganda eski shaxsiy yozishmalar unga ochilmaydi), lekin
-- chat_create_conversation shu juftlikning eski suhbatini topib, uning id'sini qaytarardi: so'rov 201, xabarlar 404.
-- Endi eski suhbatda ikkala tomon ham a'zo bo'lmasa, u arxivlanadi (direct_key bo'shatiladi, qolgan tomonda tarix
-- sifatida qoladi) va yangi suhbat yaratiladi. Maxfiylik qarori o'zgarmaydi: qaytgan a'zo eski xabarlarni ko'rmaydi.
create or replace function chat_create_conversation(p_kind text, p_title text, p_members uuid[], p_direct_key text) returns uuid
language plpgsql security definer set search_path = public, pg_temp as
$$
declare v_org uuid := app_org_id(); v_me uuid := app_user_id(); v_id uuid; v_all uuid[]; v_bad int;
begin
  if v_org is null or v_me is null then raise exception 'chat: kontekst kerak'; end if;
  select array(select distinct u from unnest(p_members || v_me) u) into v_all;
  if p_kind = 'direct' and cardinality(v_all) <> 2 then raise exception 'chat: direct suhbat 2 kishilik'; end if;
  if p_kind = 'group' and cardinality(v_all) > 200 then raise exception 'chat: guruh juda katta'; end if;
  -- barcha ishtirokchilar shu korxonaning faol a'zolari bo'lishi shart
  select count(*) into v_bad from unnest(v_all) u
    where not exists (select 1 from memberships m where m.org_id = v_org and m.user_id = u and m.status = 'active');
  if v_bad > 0 then raise exception 'chat: ishtirokchi korxona a''zosi emas' using errcode = 'P0002'; end if;
  if p_kind = 'direct' then
    select id into v_id from chat_conversations where org_id = v_org and direct_key = p_direct_key for update;
    if v_id is not null then
      if (select count(*) from chat_members where conversation_id = v_id and org_id = v_org and user_id = any(v_all)) = 2 then
        return v_id;
      end if;
      -- Bir tomon chiqib ketgan: eski suhbat arxivga (kalit noyob bo'lib qoladi), keyin yangisi yaratiladi
      update chat_conversations set direct_key = p_direct_key || '#archived:' || v_id::text where id = v_id and org_id = v_org;
    end if;
  end if;
  v_id := gen_random_uuid();
  begin
    insert into chat_conversations(id, org_id, kind, title, direct_key, created_by) values (v_id, v_org, p_kind, p_title, p_direct_key, v_me);
  exception when unique_violation then
    -- Ikki tomon bir vaqtda boshladi: ikkinchisi birinchi yaratgan suhbatni oladi
    select id into v_id from chat_conversations where org_id = v_org and direct_key = p_direct_key;
    return v_id;
  end;
  insert into chat_members(conversation_id, org_id, user_id, role)
    select v_id, v_org, u, case when u = v_me and p_kind = 'group' then 'admin' else 'member' end from unnest(v_all) u;
  return v_id;
end $$;
