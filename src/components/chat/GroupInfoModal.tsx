import { useEffect, useRef, useState } from 'react';
import { Archive, ArchiveRestore, BellOff, Camera, Check, Copy, Link2, LogOut, Pencil, Pin, PinOff, RefreshCw, Shield, ShieldOff, Trash2, UserMinus, UserPlus } from 'lucide-react';
import { apiErrorCode, apiErrorMessage } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { AVATAR_MAX_INPUT, type Decoded, decodeImage } from '../../lib/avatarImage';
import { useMembers } from '../../frontend/hooks/useOrgAdmin';
import { type ChatAttachment, type ChatConversation, type ChatPin, canOf, isArchived, isMuted, useMedia, usePins } from '../../frontend/hooks/useChat';
import { Modal, useConfirm, useToast } from '../ui/dialog';
import { Avatar } from '../Avatar';
import { AvatarCropModal } from '../AvatarCropModal';
import { ConvAvatar, isFormerDirect, titleOf, useNameCtx } from './conversation';
import { FileRow } from './MessageAttachments';
import { messageSnippet, thumbUrl } from './format';
import { type MuteDuration, inviteUrl, useGroupActions, usePinAction } from './useGroupActions';

type Tab = 'info' | 'members' | 'media' | 'files' | 'pins' | 'settings';
const btn = 'inline-flex items-center gap-1.5 rounded-lg px-3 min-h-9 text-sm disabled:opacity-40';
const btnGhost = cn(btn, 'bg-white/5 hover:bg-white/10 text-white');
const btnPrimary = cn(btn, 'bg-sky-500/80 hover:bg-sky-500 text-white');
const btnDanger = cn(btn, 'bg-red-500/15 hover:bg-red-500/25 text-red-200');
const field = 'w-full bg-black/40 border border-white/10 rounded-lg px-3 py-2 text-sm text-white outline-none focus:border-sky-500/50';

/**
 * Suhbat ma'lumotlari (docs/CHAT_GROUPS.md): guruhda — nom, tavsif, rasm, a'zolar, sozlamalar, havola; shaxsiy suhbatda —
 * ovozsiz, media/fayllar, qadalganlar. Tugmalar huquqqa qarab ko'rinadi (`can`), lekin har bir amalni server tekshiradi.
 */
export function GroupInfoModal({ orgId, myId, c, initialTab = 'info', onClose, onJump, onGone, onOpenImages }: {
  orgId: string | null; myId: string | null; c: ChatConversation; initialTab?: Tab; onClose: () => void;
  onJump: (messageId: number) => void; onGone: () => void; onOpenImages: (images: ChatAttachment[], index: number) => void;
}) {
  const { t } = useI18n();
  const group = c.kind === 'group';
  const can = canOf(c);
  const tabs: Tab[] = group ? ['info', 'members', 'media', 'files', 'pins', ...(can.admin || can.add ? ['settings' as const] : [])] : ['info', 'media', 'files', 'pins'];
  const [tab, setTab] = useState<Tab>(tabs.includes(initialTab) ? initialTab : 'info');
  const title = titleOf(c, myId, t);
  return (
    <Modal title={group ? t('ch.gi.title') : t('ch.gi.titleDirect')} onClose={onClose} className="max-w-xl">
      <div role="tablist" aria-label={t('ch.gi.title')} className="flex flex-wrap gap-1 px-3 pt-3">
        {tabs.map((x) => (
          <button key={x} type="button" role="tab" aria-selected={tab === x} onClick={() => setTab(x)} data-testid={`gi-tab-${x}`}
            className={cn('px-2 min-h-9 rounded-lg text-sm whitespace-nowrap', tab === x ? 'bg-sky-500/20 text-sky-200' : 'text-white/60 hover:bg-white/5')}>
            {t(`ch.gi.tab.${x}`)}
          </button>
        ))}
      </div>
      <div className="p-4" role="tabpanel">
        {tab === 'info' && <InfoTab orgId={orgId} myId={myId} c={c} title={title} onGone={onGone} />}
        {tab === 'members' && <MembersTab orgId={orgId} myId={myId} c={c} />}
        {tab === 'media' && <MediaTab orgId={orgId} c={c} onOpenImages={onOpenImages} />}
        {tab === 'files' && <FilesTab orgId={orgId} c={c} />}
        {tab === 'pins' && <PinsTab orgId={orgId} myId={myId} c={c} onJump={(id) => { onClose(); onJump(id); }} />}
        {tab === 'settings' && <SettingsTab orgId={orgId} c={c} onGone={onGone} />}
      </div>
    </Modal>
  );
}

function useErr() {
  const toast = useToast();
  const { t } = useI18n();
  return (e: unknown) => {
    const code = apiErrorCode(e);
    toast.error(code === 'archived' ? t('ch.gi.err.archived') : code === 'last_admin' ? t('ch.gi.err.lastAdmin') : code === 'forbidden' ? t('ch.gi.err.forbidden') : apiErrorMessage(e));
  };
}

// ---------- ma'lumot ----------
function InfoTab({ orgId, myId, c, title, onGone }: { orgId: string | null; myId: string | null; c: ChatConversation; title: string; onGone: () => void }) {
  const { t } = useI18n();
  const confirm = useConfirm();
  const toast = useToast();
  const onErr = useErr();
  const act = useGroupActions(orgId, c.id);
  const can = canOf(c);
  const group = c.kind === 'group';
  const archived = isArchived(c);
  const [editing, setEditing] = useState(false);
  const [name, setName] = useState(c.title ?? '');
  const [desc, setDesc] = useState(c.description ?? '');
  const [image, setImage] = useState<Decoded | null>(null);
  const input = useRef<HTMLInputElement>(null);
  const alive = useRef(true);
  useEffect(() => { alive.current = true; return () => { alive.current = false; }; }, []);
  useEffect(() => () => image?.dispose(), [image]);
  const canEdit = group && can.edit && !archived;

  const save = () => {
    const body: { title?: string; description?: string } = {};
    if (name.trim() !== (c.title ?? '')) body.title = name.trim();
    if (desc.trim() !== (c.description ?? '')) body.description = desc.trim();
    if (!body.title && body.description === undefined) { setEditing(false); return; }
    act.updateInfo.mutate(body, { onSuccess: () => { setEditing(false); toast.success(t('ch.gi.saved')); }, onError: onErr });
  };
  const pick = async (file: File | undefined) => {
    if (!file) return;
    if (file.size > AVATAR_MAX_INPUT) { toast.error(t('pf.err.tooBig')); return; }
    try { const img = await decodeImage(file); if (alive.current) setImage(img); else img.dispose(); } catch { toast.error(t('pf.err.notImage')); }
  };
  const photoErr = act.putPhoto.error
    ? (['invalid_image', 'unsupported_type', 'invalid_dimensions'].includes(apiErrorCode(act.putPhoto.error) ?? '') ? t('pf.err.notImage')
      : apiErrorCode(act.putPhoto.error) === 'too_large' ? t('pf.err.tooBig') : apiErrorMessage(act.putPhoto.error))
    : null;
  const leave = async () => {
    if (!myId) return;
    const sole = c.members.length <= 1;
    if (!(await confirm({ message: sole ? t('ch.gi.leaveLastConfirm') : t('ch.gi.leaveConfirm'), danger: true, confirmLabel: t('ch.gi.leave') }))) return;
    act.removeMember.mutate(myId, { onSuccess: onGone, onError: onErr });
  };

  return (
    <div className="space-y-4">
      <div className="flex items-center gap-4">
        <ConvAvatar c={c} myId={myId} title={title} size={72} />
        <div className="min-w-0 flex-1">
          <p className="text-white font-semibold text-lg break-words" data-testid="gi-name">{title}</p>
          {group && <p className="text-xs text-white/50">{t('ch.membersCount', { n: c.members.length })}</p>}
          {archived && <p className="text-xs text-amber-300 mt-0.5">{t('ch.gi.archivedNote')}</p>}
        </div>
      </div>
      {canEdit && (
        <div className="flex flex-wrap gap-2">
          <button type="button" className={btnGhost} onClick={() => input.current?.click()} disabled={act.putPhoto.isPending} data-testid="gi-photo">
            <Camera className="size-4" aria-hidden />{c.photoV ? t('ch.gi.photoChange') : t('ch.gi.photoAdd')}
          </button>
          {c.photoV && (
            <button type="button" className={btnDanger} disabled={act.deletePhoto.isPending}
              onClick={async () => { if (await confirm({ message: t('ch.gi.photoRemoveConfirm'), danger: true, confirmLabel: t('pf.remove') })) act.deletePhoto.mutate(undefined, { onError: onErr }); }}>
              <Trash2 className="size-4" aria-hidden />{t('pf.remove')}
            </button>
          )}
          {!editing && <button type="button" className={btnGhost} onClick={() => { setName(c.title ?? ''); setDesc(c.description ?? ''); setEditing(true); }} data-testid="gi-edit"><Pencil className="size-4" aria-hidden />{t('ch.gi.edit')}</button>}
          <input ref={input} type="file" accept="image/jpeg,image/png,image/webp" className="sr-only" tabIndex={-1} aria-hidden
            onChange={(e) => { void pick(e.target.files?.[0]); e.target.value = ''; }} />
        </div>
      )}
      {editing ? (
        <form className="space-y-2" onSubmit={(e) => { e.preventDefault(); save(); }}>
          <label className="block text-xs text-white/60">{t('ch.groupName')}
            <input className={cn(field, 'mt-1')} value={name} maxLength={100} required onChange={(e) => setName(e.target.value)} data-testid="gi-title-input" autoFocus />
          </label>
          <label className="block text-xs text-white/60">{t('ch.gi.description')}
            <textarea className={cn(field, 'mt-1 min-h-20')} value={desc} maxLength={500} onChange={(e) => setDesc(e.target.value)} data-testid="gi-desc-input" />
          </label>
          <div className="flex gap-2 justify-end">
            <button type="button" className={btnGhost} onClick={() => setEditing(false)}>{t('ch.cancel')}</button>
            <button type="submit" className={btnPrimary} disabled={!name.trim() || act.updateInfo.isPending} data-testid="gi-save">{t('ch.gi.save')}</button>
          </div>
        </form>
      ) : (
        group && (c.description
          ? <p className="text-sm text-white/80 whitespace-pre-wrap break-words" data-testid="gi-desc">{c.description}</p>
          : <p className="text-sm text-white/40">{t('ch.gi.noDescription')}</p>)
      )}

      <MuteRow orgId={orgId} c={c} />

      {group && (
        <button type="button" className={btnDanger} onClick={leave} disabled={act.removeMember.isPending} data-testid="gi-leave">
          <LogOut className="size-4" aria-hidden />{t('ch.gi.leave')}
        </button>
      )}
      {image && <AvatarCropModal image={image} busy={act.putPhoto.isPending} error={photoErr}
        onCancel={() => { setImage(null); act.putPhoto.reset(); }}
        onDone={(blob) => act.putPhoto.mutate(blob, { onSuccess: () => { setImage(null); toast.success(t('ch.gi.photoSaved')); } })} />}
    </div>
  );
}

const MUTES: MuteDuration[] = ['off', '1h', '8h', 'forever'];
function MuteRow({ orgId, c }: { orgId: string | null; c: ChatConversation }) {
  const { t } = useI18n();
  const onErr = useErr();
  const act = useGroupActions(orgId, c.id);
  const muted = isMuted(c);
  const forever = muted && new Date(c.mutedUntil!).getUTCFullYear() >= 9999;
  const current: MuteDuration | null = !muted ? 'off' : forever ? 'forever' : null;
  return (
    <div className="space-y-1.5">
      <p className="text-xs text-white/60 flex items-center gap-1.5"><BellOff className="size-3.5" aria-hidden />{t('ch.gi.mute')}
        {muted && !forever && <span className="text-white/80">· {t('ch.gi.mutedUntil', { time: new Date(c.mutedUntil!).toLocaleString(undefined, { hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit' }) })}</span>}
      </p>
      <div className="flex flex-wrap gap-1.5" role="group" aria-label={t('ch.gi.mute')}>
        {MUTES.map((d) => (
          <button key={d} type="button" aria-pressed={current === d} disabled={act.mute.isPending} data-testid={`gi-mute-${d}`}
            onClick={() => act.mute.mutate(d, { onError: onErr })}
            className={cn(btn, current === d ? 'bg-sky-500/25 text-sky-100' : 'bg-white/5 hover:bg-white/10 text-white/80')}>{t(`ch.gi.mute.${d}`)}</button>
        ))}
      </div>
    </div>
  );
}

// ---------- a'zolar ----------
function MembersTab({ orgId, myId, c }: { orgId: string | null; myId: string | null; c: ChatConversation }) {
  const { t } = useI18n();
  const confirm = useConfirm();
  const onErr = useErr();
  const act = useGroupActions(orgId, c.id);
  const can = canOf(c);
  const archived = isArchived(c);
  const [adding, setAdding] = useState(false);
  // Adminlar tepada, so'ng qo'shilish tartibida (o'zim — o'z guruhimda birinchi)
  const members = [...c.members].sort((x, y) => Number(y.role === 'admin') - Number(x.role === 'admin') || Number(y.userId === myId) - Number(x.userId === myId));
  return (
    <div className="space-y-3">
      {can.add && !archived && !adding && (
        <button type="button" className={btnPrimary} onClick={() => setAdding(true)} data-testid="gi-add"><UserPlus className="size-4" aria-hidden />{t('ch.gi.addMembers')}</button>
      )}
      {adding && <AddMembers orgId={orgId} c={c} onDone={() => setAdding(false)} />}
      <ul className="divide-y divide-white/5" data-testid="gi-members">
        {members.map((m) => {
          const me = m.userId === myId;
          const admin = m.role === 'admin';
          return (
            <li key={m.userId} className="flex items-center gap-3 py-2" data-testid="gi-member">
              <Avatar userId={m.userId} name={m.name} size={36} />
              <span className="flex-1 min-w-0">
                <span className="block text-sm text-white truncate">{m.name}{me && <span className="text-white/50"> ({t('ch.sys.you')})</span>}</span>
                {admin && <span className="text-[11px] text-sky-300">{t('ch.gi.admin')}</span>}
              </span>
              {can.admin && !me && !archived && (
                <span className="flex gap-1">
                  <button type="button" className={btnGhost} disabled={act.setRole.isPending} aria-label={admin ? t('ch.gi.unmakeAdmin', { name: m.name }) : t('ch.gi.makeAdmin', { name: m.name })}
                    title={admin ? t('ch.gi.unmakeAdmin', { name: m.name }) : t('ch.gi.makeAdmin', { name: m.name })}
                    onClick={() => act.setRole.mutate({ userId: m.userId, admin: !admin }, { onError: onErr })} data-testid="gi-role">
                    {admin ? <ShieldOff className="size-4" /> : <Shield className="size-4" />}
                  </button>
                  <button type="button" className={btnDanger} disabled={act.removeMember.isPending} aria-label={t('ch.gi.remove', { name: m.name })} title={t('ch.gi.remove', { name: m.name })}
                    onClick={async () => { if (await confirm({ message: t('ch.gi.removeConfirm', { name: m.name }), danger: true, confirmLabel: t('ch.gi.removeShort') })) act.removeMember.mutate(m.userId, { onError: onErr }); }}
                    data-testid="gi-remove"><UserMinus className="size-4" /></button>
                </span>
              )}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

function AddMembers({ orgId, c, onDone }: { orgId: string | null; c: ChatConversation; onDone: () => void }) {
  const { t } = useI18n();
  const onErr = useErr();
  const toast = useToast();
  const act = useGroupActions(orgId, c.id);
  const { data: members = [] } = useMembers(orgId);
  const [q, setQ] = useState('');
  const [picked, setPicked] = useState<string[]>([]);
  const inGroup = new Set(c.members.map((m) => m.userId));
  const needle = q.trim().toLocaleLowerCase();
  const list = members.filter((m) => m.status === 'active' && !inGroup.has(m.userId)
    && (!needle || m.name.toLocaleLowerCase().includes(needle) || (m.email ?? '').toLocaleLowerCase().includes(needle)));
  return (
    <div className="rounded-xl border border-white/10 p-3 space-y-2" data-testid="gi-add-panel">
      <input className={field} placeholder={t('ch.gi.search')} value={q} onChange={(e) => setQ(e.target.value)} autoFocus aria-label={t('ch.gi.search')} />
      <ul className="max-h-56 overflow-y-auto divide-y divide-white/5">
        {list.length === 0 && <li className="py-2 text-sm text-white/50">{t('ch.gi.noneToAdd')}</li>}
        {list.map((m) => {
          const on = picked.includes(m.userId);
          return (
            <li key={m.userId}>
              <button type="button" aria-pressed={on} className="w-full flex items-center gap-3 py-2 px-1 hover:bg-white/5 rounded-lg text-left"
                onClick={() => setPicked((p) => (on ? p.filter((x) => x !== m.userId) : [...p, m.userId]))}>
                <Avatar userId={m.userId} name={m.name} avatarV={m.avatarV} size={32} />
                <span className="flex-1 min-w-0 text-sm text-white truncate">{m.name}</span>
                {on && <Check className="size-4 text-sky-400" aria-hidden />}
              </button>
            </li>
          );
        })}
      </ul>
      <div className="flex justify-end gap-2">
        <button type="button" className={btnGhost} onClick={onDone}>{t('ch.cancel')}</button>
        <button type="button" className={btnPrimary} disabled={picked.length === 0 || act.addMembers.isPending} data-testid="gi-add-confirm"
          onClick={() => act.addMembers.mutate(picked, { onSuccess: () => { toast.success(t('ch.gi.added', { n: picked.length })); onDone(); }, onError: onErr })}>
          {t('ch.gi.addN', { n: picked.length })}
        </button>
      </div>
    </div>
  );
}

// ---------- media / fayllar / qadalganlar ----------
function MediaTab({ orgId, c, onOpenImages }: { orgId: string | null; c: ChatConversation; onOpenImages: (images: ChatAttachment[], index: number) => void }) {
  const { t } = useI18n();
  const { data = [], isLoading, error } = useMedia(orgId, c.id, 'media');
  if (isLoading) return <p className="text-sm text-white/50">{t('c.loading')}</p>;
  if (error) return <p role="alert" className="text-sm text-red-300">{apiErrorMessage(error)}</p>;
  if (data.length === 0) return <p className="text-sm text-white/50">{t('ch.gi.noMedia')}</p>;
  const images = data.map((x) => x.attachment);
  return (
    <ul className="grid grid-cols-3 gap-1.5" data-testid="gi-media">
      {images.map((a, i) => (
        <li key={a.id}>
          <button type="button" onClick={() => onOpenImages(images, i)} aria-label={t('ch.img.open', { name: a.name })}
            className="block w-full aspect-square overflow-hidden rounded-lg bg-white/5 focus-visible:outline-2 focus-visible:outline-sky-400">
            <img src={thumbUrl(a)} alt={a.name} loading="lazy" decoding="async" className="size-full object-cover" />
          </button>
        </li>
      ))}
    </ul>
  );
}

function FilesTab({ orgId, c }: { orgId: string | null; c: ChatConversation }) {
  const { t } = useI18n();
  const { data = [], isLoading, error } = useMedia(orgId, c.id, 'files');
  if (isLoading) return <p className="text-sm text-white/50">{t('c.loading')}</p>;
  if (error) return <p role="alert" className="text-sm text-red-300">{apiErrorMessage(error)}</p>;
  if (data.length === 0) return <p className="text-sm text-white/50">{t('ch.gi.noFiles')}</p>;
  return (
    <ul className="space-y-1.5" data-testid="gi-files">
      {data.map((x) => (
        <li key={x.attachment.id} className="space-y-0.5">
          <FileRow a={x.attachment} />
          <p className="text-[11px] text-white/40 px-1">{new Date(x.createdAt).toLocaleDateString()}</p>
        </li>
      ))}
    </ul>
  );
}

function PinsTab({ orgId, myId, c, onJump }: { orgId: string | null; myId: string | null; c: ChatConversation; onJump: (id: number) => void }) {
  const { t } = useI18n();
  const onErr = useErr();
  const { data = [], isLoading } = usePins(orgId, c.id);
  const pin = usePinAction(orgId, c.id);
  const can = canOf(c);
  // Arxivlangan guruh yoki sobiq shaxsiy suhbat — faqat o'qish: olib tashlash tugmasi yo'q (server ham rad etadi; UAT AB 10-raund)
  const readOnly = isArchived(c) || isFormerDirect(c, myId);
  // Guruhdan chiqqan muallif ham ismi bilan (korxona ma'lumotnomasidan), xabarlardagi kabi (UAT AB kuzatuvi)
  const { nameOf } = useNameCtx(c, myId, t);
  if (isLoading) return <p className="text-sm text-white/50">{t('c.loading')}</p>;
  if (data.length === 0) return <p className="text-sm text-white/50">{t('ch.gi.noPins')}</p>;
  return (
    <ul className="divide-y divide-white/5" data-testid="gi-pins">
      {data.map((p: ChatPin) => (
        <li key={p.message.id} className="flex items-start gap-2 py-2">
          <button type="button" className="flex-1 min-w-0 text-left rounded-lg hover:bg-white/5 px-1 py-0.5" onClick={() => onJump(p.message.id)}>
            <span className="block text-xs text-sky-300">{p.message.senderId === myId ? t('ch.sys.you') : nameOf(p.message.senderId)}</span>
            <span className="block text-sm text-white truncate">{messageSnippet(p.message, t)}</span>
          </button>
          {can.pin && !readOnly && (
            <button type="button" className={btnGhost} aria-label={t('ch.unpin')} title={t('ch.unpin')} disabled={pin.isPending}
              onClick={() => pin.mutate({ id: p.message.id, pinned: false }, { onError: onErr })}><PinOff className="size-4" /></button>
          )}
        </li>
      ))}
    </ul>
  );
}

// ---------- sozlamalar ----------
type SettingKey = 'membersCanEdit' | 'membersCanAdd' | 'membersCanPin' | 'historyVisible';
const SETTINGS: SettingKey[] = ['membersCanEdit', 'membersCanAdd', 'membersCanPin', 'historyVisible'];

function SettingsTab({ orgId, c, onGone }: { orgId: string | null; c: ChatConversation; onGone: () => void }) {
  const { t } = useI18n();
  const confirm = useConfirm();
  const toast = useToast();
  const onErr = useErr();
  const act = useGroupActions(orgId, c.id);
  const can = canOf(c);
  const archived = isArchived(c);
  const s = c.settings ?? { membersCanEdit: false, membersCanAdd: false, membersCanPin: false, historyVisible: true };

  const del = async () => {
    if (!(await confirm({ message: t('ch.gi.deleteConfirm', { name: c.title ?? '' }), danger: true, confirmLabel: t('ch.gi.deleteGroup') }))) return;
    act.deleteGroup.mutate(undefined, { onSuccess: () => { toast.success(t('ch.gi.deleted')); onGone(); }, onError: onErr });
  };
  return (
    <div className="space-y-5">
      {can.admin && (
        <fieldset className="space-y-2" disabled={archived || act.updateSettings.isPending}>
          <legend className="text-xs text-white/60 mb-1">{t('ch.gi.permissions')}</legend>
          {SETTINGS.map((k) => (
            <label key={k} className="flex items-start gap-3 text-sm text-white cursor-pointer">
              <input type="checkbox" className="mt-0.5 size-4 accent-sky-500" checked={s[k]} data-testid={`gi-set-${k}`}
                onChange={(e) => act.updateSettings.mutate({ [k]: e.target.checked }, { onError: onErr })} />
              <span><span className="block">{t(`ch.gi.set.${k}`)}</span><span className="block text-xs text-white/50">{t(`ch.gi.set.${k}.hint`)}</span></span>
            </label>
          ))}
        </fieldset>
      )}
      {can.add && !archived && <InviteSection orgId={orgId} c={c} />}
      {can.admin && (
        <div className="space-y-2 border-t border-white/10 pt-4">
          {archived ? (
            <button type="button" className={btnGhost} disabled={act.archive.isPending} data-testid="gi-unarchive"
              onClick={() => act.archive.mutate(false, { onSuccess: () => toast.success(t('ch.gi.unarchived')), onError: onErr })}>
              <ArchiveRestore className="size-4" aria-hidden />{t('ch.gi.unarchive')}
            </button>
          ) : (
            <button type="button" className={btnGhost} disabled={act.archive.isPending} data-testid="gi-archive"
              onClick={async () => { if (await confirm({ message: t('ch.gi.archiveConfirm'), confirmLabel: t('ch.gi.archive') })) act.archive.mutate(true, { onSuccess: () => toast.success(t('ch.gi.archivedToast')), onError: onErr }); }}>
              <Archive className="size-4" aria-hidden />{t('ch.gi.archive')}
            </button>
          )}
          <p className="text-xs text-white/50">{t('ch.gi.archiveHint')}</p>
          <button type="button" className={btnDanger} onClick={del} disabled={act.deleteGroup.isPending} data-testid="gi-delete">
            <Trash2 className="size-4" aria-hidden />{t('ch.gi.deleteGroup')}
          </button>
          <p className="text-xs text-white/50">{t('ch.gi.deleteHint')}</p>
        </div>
      )}
    </div>
  );
}

function InviteSection({ orgId, c }: { orgId: string | null; c: ChatConversation }) {
  const { t } = useI18n();
  const toast = useToast();
  const confirm = useConfirm();
  const onErr = useErr();
  const { invite } = useGroupActions(orgId, c.id);
  const { query, set } = invite;
  const { refetch } = query;
  // Yaratish, yangilash, bekor qilish — faqat admin; "a'zolar qo'sha oladi" bo'lsa oddiy a'zo faqat ko'radi va nusxa oladi
  const admin = canOf(c).admin;
  useEffect(() => { if (c.hasInvite) void refetch(); }, [c.hasInvite, refetch]);
  const token = c.hasInvite ? query.data ?? null : null;
  const url = token ? inviteUrl(token) : '';
  const copy = () => navigator.clipboard?.writeText(url).then(() => toast.success(t('ch.copied')), () => toast.error(t('ch.copyFail')));
  return (
    <div className="space-y-2 border-t border-white/10 pt-4" data-testid="gi-invite">
      <p className="text-xs text-white/60 flex items-center gap-1.5"><Link2 className="size-3.5" aria-hidden />{t('ch.gi.invite')}</p>
      <p className="text-xs text-white/50">{t('ch.gi.inviteHint')}</p>
      {token ? (
        <>
          <input readOnly value={url} className={cn(field, 'font-mono text-xs')} aria-label={t('ch.gi.invite')} onFocus={(e) => e.currentTarget.select()} data-testid="gi-invite-url" />
          <div className="flex flex-wrap gap-2">
            <button type="button" className={btnPrimary} onClick={copy}><Copy className="size-4" aria-hidden />{t('ch.copy')}</button>
            {admin && <><button type="button" className={btnGhost} disabled={set.isPending}
              onClick={async () => { if (await confirm({ message: t('ch.gi.inviteResetConfirm'), confirmLabel: t('ch.gi.inviteReset') })) set.mutate(false, { onError: onErr }); }}>
              <RefreshCw className="size-4" aria-hidden />{t('ch.gi.inviteReset')}
            </button>
            <button type="button" className={btnDanger} disabled={set.isPending} data-testid="gi-invite-revoke"
              onClick={async () => { if (await confirm({ message: t('ch.gi.inviteRevokeConfirm'), danger: true, confirmLabel: t('ch.gi.inviteRevoke') })) set.mutate(true, { onError: onErr }); }}>
              <Trash2 className="size-4" aria-hidden />{t('ch.gi.inviteRevoke')}
            </button></>}
          </div>
        </>
      ) : !admin ? (
        <p className="text-xs text-white/50" data-testid="gi-invite-none">{t('ch.gi.inviteNone')}</p>
      ) : (
        <button type="button" className={btnGhost} disabled={set.isPending} onClick={() => set.mutate(false, { onError: onErr })} data-testid="gi-invite-create">
          <Link2 className="size-4" aria-hidden />{t('ch.gi.inviteCreate')}
        </button>
      )}
    </div>
  );
}

/** Qadalgan xabarlar paneli (sarlavha ostida): oxirgi qadalgan; bosilsa — shu xabarga, raqam — ro'yxat. */
export function PinnedBar({ orgId, myId, c, onJump, onOpenList }: { orgId: string | null; myId: string | null; c: ChatConversation; onJump: (id: number) => void; onOpenList: () => void }) {
  const { t } = useI18n();
  const { data = [] } = usePins(orgId, c.id);
  const [i, setI] = useState(0);
  const { nameOf } = useNameCtx(c, myId, t);
  if (data.length === 0) return null;
  const p = data[Math.min(i, data.length - 1)];
  const who = p.message.senderId === myId ? t('ch.sys.you') : nameOf(p.message.senderId);
  return (
    <div className="px-4 py-1.5 border-b border-white/10 bg-white/[0.03] flex items-center gap-2" data-testid="chat-pinned-bar">
      <Pin className="size-4 text-sky-300 shrink-0" aria-hidden />
      <button type="button" className="flex-1 min-w-0 text-left" data-testid="chat-pinned-open"
        onClick={() => { onJump(p.message.id); setI((x) => (x + 1) % data.length); }} aria-label={t('ch.pinnedJump')}>
        <span className="block text-[11px] text-sky-300">{t('ch.pinned')}{data.length > 1 ? ` ${Math.min(i, data.length - 1) + 1}/${data.length}` : ''} · {who}</span>
        <span className="block text-xs text-white/80 truncate">{messageSnippet(p.message, t)}</span>
      </button>
      {data.length > 1 && <button type="button" className="text-xs text-sky-300 hover:text-sky-200 shrink-0 min-h-8 px-2" onClick={onOpenList}>{t('ch.pinnedAll')}</button>}
    </div>
  );
}
