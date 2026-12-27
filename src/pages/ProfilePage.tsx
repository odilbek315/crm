import React, { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { AtSign, Briefcase, Building, Camera, Lock, Phone, ShieldCheck, Trash2, User } from 'lucide-react';
import { AuthField, PasswordField, rules, useFieldErrors } from './auth/AuthField';
import { Section, Notice, btnPrimary, btnGhost, btnDanger } from './settings/ui';
import { TelegramSection } from './settings/NotificationsTab';
import { Avatar } from '../components/Avatar';
import { AvatarCropModal } from '../components/AvatarCropModal';
import { askConfirm, toastInfo } from '../components/ui/dialog';
import { apiErrorCode, apiErrorMessage } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { roleKeyLabel } from '../lib/i18n-util';
import { formatDateTime } from '../lib/locale';
import { AVATAR_MAX_INPUT, Decoded, decodeImage } from '../lib/avatarImage';
import { validPhone } from '../lib/phone';
import { useAuth } from '../lib/core/auth/AuthContext';
import {
  Profile, useCancelEmailChange, useDeleteAvatar, useLeaveOrg, useProfile, useRequestEmailChange, useUpdateProfile, useUploadAvatar,
} from '../frontend/hooks/useProfile';


const textareaClass = 'w-full bg-black/50 border border-white/10 rounded-md px-3 py-2 text-sm text-white placeholder:text-white/30 outline-none focus:border-sky-500/50 focus:ring-2 focus:ring-sky-500/10 resize-y min-h-[88px]';

function PhotoBlock({ p }: { p: Profile }) {
  const { t } = useI18n();
  const upload = useUploadAvatar();
  const remove = useDeleteAvatar();
  const input = useRef<HTMLInputElement>(null);
  const [image, setImage] = useState<Decoded | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [ok, setOk] = useState<string | null>(null);
  const alive = useRef(true);
  useEffect(() => { alive.current = true; return () => { alive.current = false; }; }, []);
  useEffect(() => () => image?.dispose(), [image]);

  const clearAll = () => { setError(null); setOk(null); upload.reset(); remove.reset(); };
  const pick = async (file: File | undefined) => {
    clearAll();
    if (!file) return;
    if (file.size > AVATAR_MAX_INPUT) { setError(t('pf.err.tooBig')); return; }
    try {
      const img = await decodeImage(file);
      if (alive.current) setImage(img); else img.dispose(); // sahifa yopilgan bo'lsa URL bo'shatiladi
    } catch { if (alive.current) setError(t('pf.err.notImage')); }
  };
  const save = (blob: Blob) => {
    upload.reset();
    upload.mutate(blob, { onSuccess: () => { setImage(null); setOk(t('pf.uploaded')); } });
  };
  const drop = async () => {
    clearAll();
    if (await askConfirm({ message: t('pf.removeConfirm'), danger: true, confirmLabel: t('pf.remove') }))
      remove.mutate(undefined, { onSuccess: () => setOk(t('pf.removed')) });
  };
  // Server rad etsa — tushunarli matn (rasm emas / juda katta), aks holda server xabari
  const uploadErr = upload.error
    ? (['invalid_image', 'unsupported_type', 'invalid_dimensions'].includes(apiErrorCode(upload.error) ?? '') ? t('pf.err.notImage')
      : apiErrorCode(upload.error) === 'too_large' ? t('pf.err.tooBig') : apiErrorMessage(upload.error))
    : null;

  return (
    <div className="flex flex-col sm:flex-row sm:items-center gap-4">
      <Avatar userId={p.id} name={p.name} avatarV={p.avatarV} size={96} />
      <div className="space-y-2">
        <div className="flex flex-wrap gap-2">
          <button type="button" className={btnPrimary} onClick={() => input.current?.click()} disabled={upload.isPending} data-testid="avatar-upload">
            <Camera className="size-4 inline mr-1" aria-hidden />{p.avatarV ? t('pf.change') : t('pf.upload')}
          </button>
          {p.avatarV && (
            <button type="button" className={btnDanger} onClick={drop} disabled={remove.isPending} data-testid="avatar-remove">
              <Trash2 className="size-4 inline mr-1" aria-hidden />{t('pf.remove')}
            </button>
          )}
        </div>
        <p className="text-xs text-white/50">{t('pf.photoHint')}</p>
        <input ref={input} type="file" accept="image/jpeg,image/png,image/webp" className="sr-only" tabIndex={-1} aria-hidden data-testid="avatar-file"
          onChange={(e) => { void pick(e.target.files?.[0]); e.target.value = ''; }} />
        <Notice error={error ?? (image ? null : uploadErr) ?? remove.error} ok={ok} />
      </div>
      {image && <AvatarCropModal image={image} busy={upload.isPending} error={uploadErr}
        onCancel={() => { setImage(null); upload.reset(); }} onDone={save} />}
    </div>
  );
}

function MainSection({ p }: { p: Profile }) {
  const { t } = useI18n();
  const update = useUpdateProfile();
  const [name, setName] = useState(p.name);
  const [about, setAbout] = useState(p.about ?? '');
  const [done, setDone] = useState(false);
  const form = useRef<HTMLFormElement>(null);
  const { errors, onBlur, validate } = useFieldErrors({
    name: () => (name.trim().length < 1 || name.trim().length > 100 ? t('pf.v.name') : undefined),
  });
  const dirty = name.trim() !== p.name || (about.trim() || null) !== (p.about ?? null);
  const submit = (e: React.FormEvent) => {
    e.preventDefault(); setDone(false);
    if (!validate(form.current)) return;
    update.mutate({ name: name.trim(), about: about.trim() }, { onSuccess: (np) => { setName(np.name); setAbout(np.about ?? ''); setDone(true); } });
  };
  return (
    <Section title={t('pf.main')} hint={t('pf.mainHint')}>
      <PhotoBlock p={p} />
      <form ref={form} noValidate onSubmit={submit} className="space-y-4" data-testid="profile-main">
        <Notice error={update.error} ok={done ? t('pf.saved') : null} />
        <AuthField label={t('pf.name')} icon={<User />} value={name} maxLength={100} required autoComplete="name"
          onChange={(e) => { setName(e.target.value); setDone(false); }} onBlur={onBlur('name')} error={errors.name} />
        <div className="space-y-2">
          <label htmlFor="pf-about" className="text-xs font-semibold text-white/70 uppercase tracking-wider">{t('pf.about')}</label>
          <textarea id="pf-about" className={textareaClass} value={about} maxLength={500} rows={3} placeholder={t('pf.aboutPh')}
            onChange={(e) => { setAbout(e.target.value); setDone(false); }} aria-describedby="pf-about-count" />
          <p id="pf-about-count" className="text-xs text-white/40 text-right">{t('pf.chars', { n: about.length, max: 500 })}</p>
        </div>
        <button type="submit" className={btnPrimary} disabled={!dirty || update.isPending}>{update.isPending ? t('pf.saving') : t('pf.save')}</button>
      </form>
    </Section>
  );
}

function OrgSection({ p }: { p: Profile }) {
  const { t } = useI18n();
  const { organizations } = useAuth();
  const update = useUpdateProfile();
  const org = p.org;
  const [title, setTitle] = useState(org?.jobTitle ?? '');
  const [phone, setPhone] = useState(org?.phone ?? '');
  const [visible, setVisible] = useState(org?.phoneVisible ?? false);
  const [done, setDone] = useState(false);
  const form = useRef<HTMLFormElement>(null);
  const { errors, onBlur, validate } = useFieldErrors({ phone: () => (phone.trim() && !validPhone(phone) ? t('pf.v.phone') : undefined) });
  const orgName = organizations.find((o) => o.id === org?.orgId)?.name ?? '';
  if (!org) return <Section title={t('pf.org')}><p className="text-sm text-white/60">{t('pf.noOrg')}</p></Section>;

  const dirty = (title.trim() || null) !== (org.jobTitle ?? null) || (phone.trim() || null) !== (org.phone ?? null) || visible !== org.phoneVisible;
  const submit = (e: React.FormEvent) => {
    e.preventDefault(); setDone(false);
    if (!validate(form.current)) return;
    update.mutate({ jobTitle: title.trim(), phone: phone.trim(), phoneVisible: visible, orgId: org.orgId }, {
      onSuccess: (np) => { setTitle(np.org?.jobTitle ?? ''); setPhone(np.org?.phone ?? ''); setVisible(np.org?.phoneVisible ?? false); setDone(true); },
    });
  };
  return (
    <Section title={t('pf.org')} hint={t('pf.orgHint', { org: orgName })}>
      <form ref={form} noValidate onSubmit={submit} className="space-y-4" data-testid="profile-org">
        <Notice error={apiErrorCode(update.error) === 'invalid_phone' ? t('pf.v.phone') : apiErrorCode(update.error) === 'org_changed' ? t('pf.orgChanged') : update.error} ok={done ? t('pf.saved') : null} />
        <div className="grid gap-4 md:grid-cols-2">
          <AuthField label={t('pf.jobTitle')} icon={<Briefcase />} value={title} maxLength={100} placeholder={t('pf.jobTitlePh')} autoComplete="organization-title"
            onChange={(e) => { setTitle(e.target.value); setDone(false); }} />
          <AuthField label={t('pf.phone')} icon={<Phone />} value={phone} maxLength={32} type="tel" inputMode="tel" placeholder="+998 90 123 45 67" autoComplete="tel"
            onChange={(e) => { setPhone(e.target.value); setDone(false); }} onBlur={onBlur('phone')} error={errors.phone} />
        </div>
        <label className="flex items-start gap-3 text-sm text-white/80 cursor-pointer">
          <input type="checkbox" className="mt-0.5 size-4 accent-sky-500" checked={visible} onChange={(e) => { setVisible(e.target.checked); setDone(false); }} data-testid="phone-visible" />
          <span>{t('pf.phoneVisible')}<span className="block text-xs text-white/50">{t('pf.phoneVisibleHint')}</span></span>
        </label>
        <button type="submit" className={btnPrimary} disabled={!dirty || update.isPending}>{update.isPending ? t('pf.saving') : t('pf.save')}</button>
      </form>
    </Section>
  );
}

function EmailSection({ p }: { p: Profile }) {
  const { t } = useI18n();
  const request = useRequestEmailChange();
  const cancel = useCancelEmailChange();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [sent, setSent] = useState<string | null>(null);
  const form = useRef<HTMLFormElement>(null);
  const { errors, onBlur, validate, reset } = useFieldErrors({
    email: () => rules.email(t, email) ?? (email.trim().toLowerCase() === p.email.toLowerCase() ? t('pf.emailSame') : undefined),
    password: () => rules.required(t, password),
    code: () => (p.mfaEnabled ? rules.required(t, code) : undefined),
  });
  const code_ = apiErrorCode(request.error);
  const err = code_ === 'reauth_failed' ? t('pf.emailWrong') : code_ === 'same_email' ? t('pf.emailSame') : code_ === 'too_soon' ? t('pf.emailSoon') : code_ === 'too_many' ? t('pf.emailTooMany') : request.error;
  const submit = (e: React.FormEvent) => {
    e.preventDefault(); setSent(null); cancel.reset();
    if (!validate(form.current)) return;
    const newEmail = email.trim();
    request.mutate({ newEmail, password, ...(p.mfaEnabled ? { code: code.trim() } : {}) }, {
      onSuccess: () => { setSent(newEmail); setEmail(''); setPassword(''); setCode(''); reset(); },
    });
  };
  return (
    <Section title={t('pf.email')} hint={t('pf.emailHint')}>
      <p className="text-sm text-white/70">{t('pf.emailCurrent')}: <span className="text-white font-medium break-all" data-testid="current-email">{p.email}</span></p>
      {sent && <Notice ok={t('pf.emailSent', { email: sent })} />}
      {cancel.isSuccess && !p.pendingEmail && <Notice ok={t('pf.emailCancelled')} />}
      {p.pendingEmail && (
        <div className="rounded-md border border-amber-500/30 bg-amber-500/10 p-3 flex flex-wrap items-center gap-3" data-testid="pending-email">
          <p className="text-sm text-amber-200 flex-1 min-w-0 break-words">{t('pf.emailPending', { email: p.pendingEmail.email, date: formatDateTime(p.pendingEmail.expiresAt) })}</p>
          <button type="button" className={btnGhost} disabled={cancel.isPending} onClick={() => { setSent(null); cancel.mutate(); }}>{t('pf.emailCancel')}</button>
        </div>
      )}
      <form ref={form} noValidate onSubmit={submit} className="grid gap-4 md:grid-cols-3" data-testid="email-change">
        <div className="md:col-span-3"><Notice error={err} /></div>
        <AuthField label={t('pf.emailNew')} icon={<AtSign />} type="email" autoComplete="email" value={email} maxLength={254} required
          onChange={(e) => setEmail(e.target.value)} onBlur={onBlur('email')} error={errors.email} />
        <PasswordField label={t('au.currentPw')} icon={<Lock />} autoComplete="current-password" value={password} maxLength={128} required
          onChange={(e) => setPassword(e.target.value)} onBlur={onBlur('password')} error={errors.password} />
        {p.mfaEnabled && (
          <AuthField label={t('sec.codeOrRecovery')} icon={<ShieldCheck />} autoComplete="one-time-code" value={code} maxLength={64} required
            onChange={(e) => setCode(e.target.value)} onBlur={onBlur('code')} error={errors.code} />
        )}
        <div className="md:col-span-3">
          <button type="submit" className={btnPrimary} disabled={request.isPending}>{request.isPending ? t('au.checking') : t('pf.emailSubmit')}</button>
        </div>
      </form>
    </Section>
  );
}

function OrgsSection() {
  const { t } = useI18n();
  const { organizations, activeOrgId, switchOrg } = useAuth();
  const leave = useLeaveOrg();
  const [switchError, setSwitchError] = useState<unknown>(null);
  const doLeave = async (id: string, name: string) => {
    if (await askConfirm({ title: t('pf.leaveTitle'), message: t('pf.leaveConfirm', { org: name }), danger: true, confirmLabel: t('pf.leave') }))
      leave.mutate(id, { onSuccess: () => toastInfo(t('pf.left')) }); // joriy korxonadan chiqilsa sahifa qayta quriladi — xabar toast'da
  };
  return (
    <Section title={t('pf.orgs')} hint={t('pf.orgsHint')}>
      <Notice error={leave.error ?? switchError} />
      <ul className="divide-y divide-white/5" data-testid="my-orgs">
        {organizations.map((o) => {
          const owner = o.role === 'owner';
          return (
            <li key={o.id} className="flex flex-wrap items-center gap-3 py-3">
              <Building className="size-4 text-white/40 shrink-0" aria-hidden />
              <div className="flex-1 min-w-0">
                <p className="text-sm text-white truncate">{o.name}{o.id === activeOrgId && <span className="ml-2 text-xs text-sky-300">{t('pf.current')}</span>}</p>
                <p className="text-xs text-white/50">{roleKeyLabel(t, o.role, o.role)}</p>
              </div>
              {o.id !== activeOrgId && (
                <button type="button" className={btnGhost} onClick={() => { setSwitchError(null); switchOrg(o.id).catch(setSwitchError); }}>{t('pf.switch')}</button>
              )}
              {owner
                ? <span className="text-xs text-white/40" title={t('pf.ownerNoLeave')}>{t('pf.ownerNoLeave')}</span>
                : <button type="button" className={btnDanger} disabled={leave.isPending} onClick={() => doLeave(o.id, o.name)} data-testid={`leave-${o.id}`}>{t('pf.leave')}</button>}
            </li>
          );
        })}
      </ul>
    </Section>
  );
}

/** Profil: rasm, ism va "o'zim haqimda" (hamma korxonada), lavozim/telefon (joriy korxonada), email, korxonalar, Telegram. */
export function ProfilePage() {
  const { t } = useI18n();
  const { activeOrgId } = useAuth();
  const { data: p, isLoading, error } = useProfile();
  return (
    <div className="max-w-4xl mx-auto space-y-6" data-testid="profile-page">
      <header>
        <h1 className="text-2xl font-display font-bold text-white">{t('pf.title')}</h1>
        <p className="text-sm text-white/60 mt-1">{t('pf.hint')}</p>
      </header>
      {isLoading && <p className="text-sm text-white/50">{t('c.loading')}</p>}
      <Notice error={error} />
      {p && (
        <>
          {/* Forma o'z holatini saqlaydi (saqlangach javobdan yangilanadi); korxona almashsa — qayta boshlanadi */}
          <MainSection p={p} />
          <OrgSection key={`org-${activeOrgId}`} p={p} />
          <EmailSection p={p} />
          <OrgsSection />
          {activeOrgId && <TelegramSection title={t('pf.telegram')} />}
          <Section title={t('pf.security')} hint={t('pf.securityHint')}>
            <Link to="/settings?tab=security" className={`${btnGhost} inline-flex items-center gap-2`}><ShieldCheck className="size-4" aria-hidden />{t('pf.securityOpen')}</Link>
          </Section>
        </>
      )}
    </div>
  );
}
