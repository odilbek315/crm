import { useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { useNavigate } from 'react-router-dom';
import { Mail, MessageSquare, Phone, UserPen } from 'lucide-react';
import { Modal } from './ui/dialog';
import { Avatar } from './Avatar';
import { useI18n } from '../lib/i18n';
import { roleLabel } from '../lib/i18n-util';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useCan } from '../frontend/hooks/useCan';
import { usePeople } from '../frontend/hooks/usePersonName';
import { cn } from '../lib/utils';
import { telHref } from '../lib/phone';

/** mailto: — manzil kodlanadi: "?bcc=…" kabi qo'shimcha parametr qo'shib bo'lmasin. */
const mailtoHref = (email: string) => `mailto:${encodeURIComponent(email).replace('%40', '@')}`;


const action = 'inline-flex items-center justify-center gap-2 px-3 py-2 rounded-lg text-sm border transition-colors';

/** Hamkasb kartochkasi (modal): rasm, ism, lavozim, rol, o'zi haqida, email, telefon (ruxsat bo'lsa) va tezkor aloqa tugmalari. */
export function PersonCardModal({ userId, fallbackName, onClose }: { userId: string; fallbackName?: string; onClose: () => void }) {
  const { t } = useI18n();
  const navigate = useNavigate();
  const { user } = useAuth();
  const can = useCan();
  const people = usePeople();
  const person = people(userId);
  const mine = user?.id === userId;
  const name = person?.name ?? fallbackName ?? '';

  return (
    <Modal title={t('pc.title')} onClose={onClose} className="max-w-sm">
      <div className="p-5 space-y-4" data-testid="person-card">
        <div className="flex items-center gap-4">
          <Avatar userId={userId} name={name || '?'} avatarV={person?.avatarV} size={72} />
          <div className="min-w-0">
            <p className="text-lg font-semibold text-white break-words">{name}{mine && <span className="ml-2 text-xs font-normal text-white/50">({t('pc.you')})</span>}</p>
            {person?.jobTitle && <p className="text-sm text-white/70 break-words">{person.jobTitle}</p>}
            {person && <p className="text-xs text-white/50 mt-0.5">{roleLabel(t, person.roleId, person.roleName)}</p>}
          </div>
        </div>
        {!person && <p className="text-sm text-white/50">{people.loading ? t('c.loading') : t('pc.notFound')}</p>}
        {person?.about && <p className="text-sm text-white/80 whitespace-pre-line break-words border-l-2 border-white/10 pl-3">{person.about}</p>}
        {person && (
          <dl className="text-sm space-y-2">
            <div className="flex items-center gap-2 min-w-0">
              <dt className="sr-only">{t('pf.email')}</dt>
              <Mail className="size-4 text-white/40 shrink-0" aria-hidden />
              <dd className="min-w-0 truncate"><a className="text-sky-300 hover:underline" href={mailtoHref(person.email)}>{person.email}</a></dd>
            </div>
            <div className="flex items-center gap-2">
              <dt className="sr-only">{t('pf.phone')}</dt>
              <Phone className="size-4 text-white/40 shrink-0" aria-hidden />
              <dd>{person.phone
                ? <a className="text-sky-300 hover:underline" href={telHref(person.phone)}>{person.phone}</a>
                : <span className="text-white/40">{t('pc.phoneHidden')}</span>}</dd>
            </div>
          </dl>
        )}
        <div className="flex flex-wrap gap-2 pt-1">
          {mine ? (
            <button type="button" className={cn(action, 'bg-sky-500/15 text-sky-300 border-sky-500/30 hover:bg-sky-500/25')} onClick={() => { onClose(); navigate('/profile'); }}>
              <UserPen className="size-4" aria-hidden /> {t('pc.editMine')}
            </button>
          ) : person && (
            <>
              {can('chat.use') && (
                <button type="button" className={cn(action, 'bg-sky-500/15 text-sky-300 border-sky-500/30 hover:bg-sky-500/25')}
                  onClick={() => { onClose(); navigate('/chat', { state: { dm: userId } }); }}>
                  <MessageSquare className="size-4" aria-hidden /> {t('pc.chat')}
                </button>
              )}
              {person.phone && (
                <a className={cn(action, 'bg-emerald-500/10 text-emerald-300 border-emerald-500/30 hover:bg-emerald-500/20')} href={telHref(person.phone)}>
                  <Phone className="size-4" aria-hidden /> {t('pc.call')}
                </a>
              )}
              <a className={cn(action, 'bg-white/5 text-white/80 border-white/10 hover:bg-white/10')} href={mailtoHref(person.email)}>
                <Mail className="size-4" aria-hidden /> {t('pc.mail')}
              </a>
            </>
          )}
        </div>
      </div>
    </Modal>
  );
}

/**
 * Ism (ixtiyoriy rasm bilan) — bosilsa hamkasb kartochkasi ochiladi. Jadval, chat va vazifalarda ismlar o'rniga ishlatiladi.
 * `name` berilmasa a'zolar ro'yxatidan olinadi.
 */
export function PersonLink({ userId, name, avatar = true, size = 24, className, children }: {
  userId: string;
  name?: string;
  avatar?: boolean;
  size?: number;
  className?: string;
  children?: ReactNode;
}) {
  const { t } = useI18n();
  const person = usePeople()(userId);
  const [open, setOpen] = useState(false);
  const label = person?.name ?? name ?? '';
  if (!label) return null; // ism noma'lum (huquq yo'q yoki a'zo emas) — bo'sh tugma ko'rsatilmaydi
  return (
    <>
      <button type="button" onClick={(e) => { e.stopPropagation(); setOpen(true); }}
        className={cn('inline-flex items-center gap-2 min-w-0 max-w-full text-left rounded-md hover:text-sky-300 focus-visible:outline focus-visible:outline-2 focus-visible:outline-sky-500/60', className)}>
        {avatar && <Avatar userId={userId} name={label || '?'} avatarV={person?.avatarV} size={size} />}
        {children ?? <span className="truncate">{label}</span>}
        <span className="sr-only">{t('pc.openHint')}</span>
      </button>
      {/* Portal: kartochka jadval qatori/havola ichida qolmasin; hodisalar ham ota elementga (masalan, qator bosilishi) o'tmasin */}
      {open && createPortal(
        <div onClick={(e) => e.stopPropagation()} onMouseDown={(e) => e.stopPropagation()} onKeyDown={(e) => e.stopPropagation()}>
          <PersonCardModal userId={userId} fallbackName={label} onClose={() => setOpen(false)} />
        </div>, document.body)}
    </>
  );
}
