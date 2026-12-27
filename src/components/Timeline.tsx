import { useState } from 'react';
import { Phone, Users, Mail, StickyNote, Pencil, Trash2, History, ArrowRight, PlusCircle, RefreshCw, Trash, Undo2 } from 'lucide-react';
import { Card, CardContent } from './ui/card';
import { Button } from './ui/button';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMembers } from '../frontend/hooks/useOrgAdmin';
import { useI18n } from '../lib/i18n';
import {
  ActivityKind, TimelineEntity, TimelineItem, useActivityMutations, useActivityVersions, useTimeline,
} from '../frontend/hooks/useTimeline';
import { askConfirm } from './ui/dialog';
import { changeValue, fieldLabel } from '../lib/i18n-util';
import { RefName, REF_ROUTE } from './RefName';

const KIND_LABELS: Record<string, { label: string; icon: typeof Phone }> = {
  note: { label: 'tl.kind.note', icon: StickyNote }, call: { label: 'tl.kind.call', icon: Phone },
  meeting: { label: 'tl.kind.meeting', icon: Users }, email: { label: 'tl.kind.email', icon: Mail },
};

const fmt = (v: unknown) => (v === null || v === undefined || v === '' ? '—' : typeof v === 'object' ? (Array.isArray(v) ? v.join(', ') : Object.entries(v as Record<string, unknown>).map(([k, x]) => `${k}: ${String(x)}`).join(', ')) : String(v));
const when = (iso: string) => new Date(iso).toLocaleString(undefined, { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });

function Versions({ id }: { id: string }) {
  const { t } = useI18n();
  const { data = [] } = useActivityVersions(id);
  return (
    <div className="mt-2 space-y-2 border-l border-white/10 pl-3">
      {data.map((v, i) => (
        <div key={i} className="text-xs text-white/50">
          <span className="text-white/30">{when(v.at)} · {v.editedByName ?? '—'} — {t('tl.prevText')}:</span>
          <p className="whitespace-pre-wrap">{[v.title, v.body].filter(Boolean).join(' — ')}</p>
        </div>
      ))}
    </div>
  );
}

function Row({ item, canEditId, onEdit, onDelete }: {
  item: TimelineItem; canEditId: string | null; onEdit: (i: TimelineItem) => void; onDelete: (i: TimelineItem) => void;
}) {
  const { t } = useI18n();
  const [showVersions, setShowVersions] = useState(false);
  const { activeOrgId } = useAuth();
  const { data: members = [] } = useMembers(activeOrgId);
  const person = (v: unknown) => members.find((m) => m.userId === v)?.name ?? fmt(v);
  let icon = <RefreshCw className="size-4" />;
  let content: React.ReactNode = null;

  if (item.type === 'activity') {
    const k = KIND_LABELS[item.kind] ?? KIND_LABELS.note; const Icon = k.icon;
    icon = <Icon className="size-4" />;
    content = (
      <>
        <p className="text-sm text-white"><span className="text-sky-300 font-medium">{t(k.label)}</span>{item.title ? ` · ${item.title}` : ''}</p>
        {item.body && <p className="text-sm text-white/70 whitespace-pre-wrap mt-1">{item.body}</p>}
        {item.edited && item.activityId && (
          <button className="text-[11px] text-white/40 hover:text-white mt-1 inline-flex items-center gap-1" onClick={() => setShowVersions((s) => !s)}>
            <History className="size-3" /> {t('tl.edited')}
          </button>
        )}
        {showVersions && item.activityId && <Versions id={item.activityId} />}
      </>
    );
  } else if (item.type === 'stage') {
    const d = item.data as { from: string | null; to: string; lostReason: string | null };
    icon = <ArrowRight className="size-4" />;
    content = (
      <p className="text-sm text-white">
        {d.from ? <>{t('tl.stage')}: <span className="text-white/60">{d.from}</span> → <span className="font-medium">{d.to}</span></> : <>{t('tl.dealCreated')}: <span className="font-medium">{d.to}</span></>}
        {d.lostReason && <span className="text-red-300"> · {t('tl.reason')}: {d.lostReason}</span>}
        {item.body && <span className="text-white/50"> · {item.body}</span>}
      </p>
    );
  } else {
    if (item.kind === 'create') { icon = <PlusCircle className="size-4" />; content = <p className="text-sm text-white">{t('tl.created')}</p>; }
    else if (item.kind === 'delete') { icon = <Trash className="size-4" />; content = <p className="text-sm text-red-300">{t('tl.deleted')}</p>; }
    else if (item.kind === 'restore') { icon = <Undo2 className="size-4" />; content = <p className="text-sm text-white">{t('tl.restored')}</p>; }
    else {
      const d = (item.data ?? {}) as Record<string, { old: unknown; new: unknown }>;
      content = (
        <div className="space-y-1">
          {Object.entries(d).map(([f, v]) => {
            const show = (x: unknown): React.ReactNode => {
              if (x === null || x === undefined || x === '') return '—';
              if (f === 'owner_user_id' || f === 'assignee_user_id') return person(x); // UUID o'rniga ism
              if (REF_ROUTE[f] && typeof x === 'string') return <RefName field={f} id={x} />;
              return changeValue(t, x, f, (id) => members.find((m) => m.userId === id)?.name) ?? fmt(x);
            };
            return (
            <p key={f} className="text-sm text-white/80">
              <span className="text-white/50">{fieldLabel(t, f)}:</span> <span className="line-through text-white/40">{show(v.old)}</span> → <span className="text-white">{show(v.new)}</span>
            </p>
            );
          })}
        </div>
      );
    }
  }

  return (
    <div className="flex gap-3">
      <div className="size-8 shrink-0 rounded-full border border-white/10 bg-black/60 text-sky-400 flex items-center justify-center">{icon}</div>
      <div className="flex-1 min-w-0 pb-4">
        <div className="flex items-center justify-between gap-2">
          <span className="text-xs text-white/40">{item.actorName ?? t('tl.system')} · {when(item.at)}</span>
          {item.type === 'activity' && item.authorId === canEditId && (
            <span className="flex gap-1">
              <button className="text-white/40 hover:text-white p-1" aria-label={t('tl.edit')} onClick={() => onEdit(item)}><Pencil className="size-3.5" /></button>
              <button className="text-white/40 hover:text-red-400 p-1" aria-label={t('tl.delete')} onClick={() => onDelete(item)}><Trash2 className="size-3.5" /></button>
            </span>
          )}
        </div>
        {content}
      </div>
    </div>
  );
}

export function Timeline({ entity, id, allowActivities = true, canWrite = true }: { entity: TimelineEntity; id: string | undefined; allowActivities?: boolean; canWrite?: boolean }) {
  const { t } = useI18n();
  const { data = [], isLoading } = useTimeline(entity, id);
  const m = useActivityMutations(entity, id);
  const { user } = useAuth();
  const [kind, setKind] = useState<ActivityKind>('note');
  const [title, setTitle] = useState('');
  const [body, setBody] = useState('');
  const [editing, setEditing] = useState<TimelineItem | null>(null);
  const [error, setError] = useState('');

  const save = async () => {
    setError('');
    try {
      if (editing?.activityId) await m.update.mutateAsync({ id: editing.activityId, title, body });
      else await m.create.mutateAsync({ kind, title, body });
      setTitle(''); setBody(''); setEditing(null);
    } catch (e: any) { setError(e?.response?.data?.title ?? t('tl.saveFailed')); }
  };

  return (
    <div className="space-y-4">
      {allowActivities && canWrite && (
        <Card className="glass-card border-white/10">
          <CardContent className="p-4 space-y-3">
            {!editing && (
              <div className="flex gap-2 flex-wrap">
                {(Object.keys(KIND_LABELS) as ActivityKind[]).map((k) => (
                  <button key={k} onClick={() => setKind(k)}
                    className={`px-3 py-1 rounded-full text-xs border ${kind === k ? 'bg-sky-500/20 text-sky-300 border-sky-500/40' : 'text-white/50 border-white/10 hover:text-white'}`}>
                    {t(KIND_LABELS[k].label)}
                  </button>
                ))}
              </div>
            )}
            <input value={title} onChange={(e) => setTitle(e.target.value)} placeholder={t('tl.titlePh')} maxLength={200}
              className="w-full bg-black/40 border border-white/10 rounded-lg px-3 py-2 text-sm text-white" />
            <textarea value={body} onChange={(e) => setBody(e.target.value)} placeholder={t('tl.bodyPh')} rows={3} maxLength={5000}
              className="w-full bg-black/40 border border-white/10 rounded-lg px-3 py-2 text-sm text-white" />
            {error && <p className="text-xs text-red-400">{error}</p>}
            <div className="flex justify-end gap-2">
              {editing && <Button variant="ghost" onClick={() => { setEditing(null); setTitle(''); setBody(''); }}>{t('tl.cancel')}</Button>}
              <Button onClick={save} disabled={(!title.trim() && !body.trim()) || m.create.isPending || m.update.isPending}>
                {editing ? t('tl.save') : t('tl.add')}
              </Button>
            </div>
          </CardContent>
        </Card>
      )}
      <Card className="glass-card border-white/10">
        <CardContent className="p-5">
          {isLoading && <p className="text-sm text-white/40">{t('tl.loading')}</p>}
          {!isLoading && data.length === 0 && <p className="text-sm text-white/40">{t('tl.empty')}</p>}
          {data.map((it, i) => (
            <Row key={`${it.type}-${it.at}-${i}`} item={it} canEditId={user?.id ?? null}
              onEdit={(x) => { setEditing(x); setTitle(x.title ?? ''); setBody(x.body ?? ''); }}
              onDelete={(x) => x.activityId && void askConfirm({ message: t('tl.confirmDelete'), danger: true }).then((ok) => ok && m.remove.mutate(x.activityId!))} />
          ))}
        </CardContent>
      </Card>
    </div>
  );
}
