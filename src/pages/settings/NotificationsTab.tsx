import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { Send } from 'lucide-react';
import { api } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { useMyTelegram } from '../../frontend/hooks/useAutomation';
import { Section, Notice, btnPrimary, btnDanger } from './ui';

/** Telegram ulash bo'limi (Sozlamalar va Profil sahifasida bir xil). */
export function TelegramSection({ title }: { title?: string }) {
  const { t } = useI18n();
  const qc = useQueryClient();
  const { data } = useMyTelegram();
  const [error, setError] = useState<unknown>(null);
  const [link, setLink] = useState<string | null>(null);

  const connect = async () => {
    setError(null);
    try {
      const r = (await api.post('/me/telegram/link')).data as { url: string };
      setLink(r.url);
      window.open(r.url, '_blank', 'noopener,noreferrer');
    } catch (e) { setError(e); }
  };
  const disconnect = async () => {
    setError(null);
    try { await api.delete('/me/telegram'); setLink(null); qc.invalidateQueries({ queryKey: ['me', 'telegram'] }); } catch (e) { setError(e); }
  };

  return (
      <Section title={title ?? t('nf.telegram')} hint={t('nf.telegramHint')}>
        <Notice error={error} />
        {data && !data.botEnabled && <p className="text-sm text-white/50" data-testid="tg-status">{t('nf.noBot')}</p>}
        {data?.botEnabled && data.linked && (
          <div className="flex items-center gap-3" data-testid="tg-status">
            <span className="text-sm text-emerald-300">{t('nf.linked')}{data.username ? ` (@${data.username})` : ''}</span>
            <button type="button" className={btnDanger} onClick={disconnect}>{t('nf.unlink')}</button>
          </div>
        )}
        {data?.botEnabled && !data.linked && (
          <div className="space-y-2" data-testid="tg-status">
            <button type="button" className={btnPrimary} onClick={connect}><Send className="size-4 inline mr-1" />{t('nf.link')}</button>
            {link && (
              <p className="text-xs text-white/60">{t('nf.linkHint')} <a className="text-sky-300 underline break-all" href={link} target="_blank" rel="noopener noreferrer" data-testid="tg-link">{link}</a></p>
            )}
          </div>
        )}
      </Section>
  );
}

/** Xodimning shaxsiy bildirishnomalari: korxona boti orqali Telegram'ga. */
export function NotificationsTab() {
  return <div className="space-y-6"><TelegramSection /></div>;
}
