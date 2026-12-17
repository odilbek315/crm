import React, { useState } from 'react';
import { Phone } from 'lucide-react';
import { useI18n } from '../lib/i18n';
import { apiErrorMessage } from '../lib/api';
import { useOriginate, useTelephonyStatus } from '../frontend/hooks/useTelephony';

/** Telefon raqami: ATS orqali qo'ng'iroq (click-to-call) sozlangan bo'lsa — tugma, aks holda tel: havola. */
export function PhoneLink({ number }: { number: string | null | undefined }) {
  const { t } = useI18n();
  const status = useTelephonyStatus();
  const call = useOriginate();
  const [msg, setMsg] = useState<string | null>(null);
  if (!number) return <span className="text-sm text-white/50">{t('lp.notEntered')}</span>;
  const pbx = !!status.data?.clickToCall && !!status.data?.ext;
  return (
    <span className="inline-flex items-center gap-2">
      <a href={`tel:${number.replace(/[^+\d]/g, '')}`} className="text-sm font-medium text-white hover:text-sky-300">{number}</a>
      {pbx && (
        <button type="button" data-testid="click-to-call" disabled={call.isPending} title={t('tel.callVia', { ext: status.data!.ext! })}
          onClick={() => { setMsg(null); call.mutate(number, { onSuccess: () => setMsg(t('tel.calling')), onError: (e) => setMsg(apiErrorMessage(e)) }); }}
          className="p-1 rounded-md text-emerald-300 hover:bg-emerald-500/10 disabled:opacity-40">
          <Phone className="size-4" />
        </button>
      )}
      {msg && <span role="status" className="text-xs text-white/60">{msg}</span>}
    </span>
  );
}
