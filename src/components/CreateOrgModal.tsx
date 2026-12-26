import { FormModal } from './FormModal';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useI18n } from '../lib/i18n';

/**
 * O'z korxonasini yaratish: foydalanuvchi Owner bo'ladi, korxona bepul tarifda boshlanadi va sessiya darhol unga o'tadi.
 * Limit (standart 3) serverda; oshib ketsa — tarjima qilingan xato oyna ichida ko'rinadi.
 */
export function CreateOrgModal({ onClose }: { onClose: () => void }) {
  const { t } = useI18n();
  const { createOrg } = useAuth();
  return (
    <FormModal
      title={t('org.new.title')}
      submitLabel={t('org.new.submit')}
      fields={[{ name: 'name', label: t('org.new.name'), required: true, maxLength: 100, hint: t('org.new.hint') }]}
      onSubmit={(v) => createOrg(v.name.trim())}
      onClose={onClose}
    />
  );
}
