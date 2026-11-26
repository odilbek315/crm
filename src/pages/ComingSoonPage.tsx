import { Link } from 'react-router-dom';
import { Clock } from 'lucide-react';
import { Card } from '../components/ui/card';
import { useI18n } from '../lib/i18n';

/** Hali tayyor bo'lmagan bo'lim. Eski demo sahifa fayllari saqlangan — tayyor bo'lganda marshrutga qaytariladi. */
export function ComingSoonPage({ titleKey }: { titleKey: string }) {
  const { t } = useI18n();
  return (
    <div className="flex h-[70vh] items-center justify-center">
      <Card className="glass-card border-white/10 p-10 text-center max-w-md">
        <Clock className="size-12 text-amber-400 mx-auto mb-4" />
        <h1 className="text-2xl font-display font-bold text-white">{t(titleKey)}</h1>
        <p className="text-amber-300 mt-3 font-semibold">{t('soon.title')}</p>
        <p className="text-white/60 mt-1 text-sm">{t('soon.text')}</p>
        <Link to="/" className="inline-block mt-6 text-sky-400 hover:underline text-sm">{t('soon.back')}</Link>
      </Card>
    </div>
  );
}
