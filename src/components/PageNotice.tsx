import { Link } from 'react-router-dom';
import { useI18n } from '../lib/i18n';

/** Sahifa o'rnidagi tushuntirish: bo'sh ekran yoki cheksiz yuklanish o'rniga. */
export function PageNotice({ title, text }: { title: string; text: string }) {
  const { t } = useI18n();
  return (
    <div role="alert" className="max-w-md mx-auto mt-16 glass-card rounded-2xl p-6 text-center space-y-3">
      <h2 className="text-lg font-bold text-white">{title}</h2>
      <p className="text-sm text-white/60">{text}</p>
      <Link to="/" className="inline-block text-sm text-sky-400 hover:underline">{t('pg.home')}</Link>
    </div>
  );
}

export function NotFound() {
  const { t } = useI18n();
  return <PageNotice title={t('pg.notFound')} text={t('pg.notFoundText')} />;
}

export function NoAccess() {
  const { t } = useI18n();
  return <PageNotice title={t('pg.noAccess')} text={t('pg.noAccessText')} />;
}
