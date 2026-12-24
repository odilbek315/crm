import React, { useSyncExternalStore } from 'react';
import { AlertTriangle } from 'lucide-react';
import { LIST_ALL_MAX, listTruncation } from '../lib/api';
import { useI18n } from '../lib/i18n';

/** `listAll` ro'yxatni chegarada to'xtatgan bo'lsa ko'rinadigan ogohlantirish (jim qisqartirish o'rniga). */
export function TruncatedNotice({ path }: { path: string }) {
  const { t } = useI18n();
  const cut = useSyncExternalStore(listTruncation.subscribe, () => listTruncation.get(path));
  if (!cut) return null;
  return (
    <div role="status" data-testid="list-truncated" className="flex items-start gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
      <AlertTriangle className="size-4 shrink-0 mt-0.5" />
      <span>{t('lt.truncated', { n: LIST_ALL_MAX })}</span>
    </div>
  );
}
