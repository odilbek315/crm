import { Fragment } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { api } from '../lib/api';
import { useI18n } from '../lib/i18n';

export const REF_ROUTE: Record<string, string> = { customer_id: 'customers', deal_id: 'deals', lead_id: 'leads' };

/** Bog'langan yozuv (mijoz, bitim, lid) UUID o'rniga nomi bilan, havola sifatida. */
export function RefName({ field, id }: { field: string; id: string }) {
  const route = REF_ROUTE[field];
  const { data, isError } = useQuery({
    queryKey: [route, id], staleTime: 60_000, retry: false,
    queryFn: async () => (await api.get(`/${route}/${id}`)).data as { name?: string; title?: string },
  });
  if (isError) return <>—</>; // o'chirilgan yoki ko'rish huquqi yo'q
  const label = data?.name ?? data?.title ?? '…';
  return <Link to={`/${route}/${id}`} onClick={(e) => e.stopPropagation()} className="underline decoration-white/20 hover:decoration-white">{label}</Link>;
}

const REF_PATH = /\/(leads|customers|deals)\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})/gi;
const FIELD_OF: Record<string, string> = { leads: 'lead_id', customers: 'customer_id', deals: 'deal_id' };

/**
 * Vazifa tavsifi: avtomatika qo'ygan "/leads/<id>" kabi yo'llar yozuv nomi bilan havolaga aylanadi,
 * tizim yozgan "Avtomatika:" / "Lid:" sarlavhalari joriy tilda.
 */
export function TaskDescription({ text }: { text: string }) {
  const { t } = useI18n();
  const localized = text.replace(/^Avtomatika: /m, `${t('tk.autoPrefix')}: `).replace(/^Lid: (?=\/leads\/)/m, `${t('tk.leadPrefix')}: `);
  const parts: React.ReactNode[] = [];
  let last = 0;
  for (const m of localized.matchAll(REF_PATH)) {
    parts.push(localized.slice(last, m.index));
    parts.push(<RefName key={m.index} field={FIELD_OF[m[1].toLowerCase()]} id={m[2]} />);
    last = m.index! + m[0].length;
  }
  parts.push(localized.slice(last));
  return <>{parts.map((p, i) => <Fragment key={i}>{p}</Fragment>)}</>;
}
