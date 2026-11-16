import { useState } from 'react';
import { Phone, Users, Mail, StickyNote, Pencil, Trash2, History, ArrowRight, PlusCircle, RefreshCw, Trash, Undo2 } from 'lucide-react';
import { Card, CardContent } from './ui/card';
import { Button } from './ui/button';
import { useAuth } from '../lib/core/auth/AuthContext';
import {
  ActivityKind, TimelineEntity, TimelineItem, useActivityMutations, useActivityVersions, useTimeline,
} from '../frontend/hooks/useTimeline';

const FIELD_LABELS: Record<string, string> = {
  name: 'Nomi', email: 'Email', phone: 'Telefon', company: 'Kompaniya', status: 'Holat', title: 'Sarlavha', value: 'Qiymat',
  expected_close: 'Kutilayotgan yopilish sanasi', customer_id: 'Mijoz', source: 'Manba', score: 'Ball', description: 'Tavsif',
  due_date: 'Muddat', priority: 'Muhimlik', assignee_user_id: 'Mas\'ul', owner_user_id: 'Egasi', team_id: 'Jamoa', amount: 'Summa',
  price: 'Narx', cost: 'Tannarx', stock: 'Qoldiq', sku: 'SKU', category: 'Toifa', brand: 'Brend', type: 'Tur', url: 'Havola',
  department: 'Bo\'lim', role: 'Lavozim', size: 'Hajm', paid_at: 'To\'langan vaqt', decided_at: 'Qaror vaqti',
};
const KIND_LABELS: Record<string, { label: string; icon: typeof Phone }> = {
  note: { label: 'Izoh', icon: StickyNote }, call: { label: 'Qo\'ng\'iroq', icon: Phone },
  meeting: { label: 'Uchrashuv', icon: Users }, email: { label: 'Xat', icon: Mail },
};

const fmt = (v: unknown) => (v === null || v === undefined || v === '' ? '—' : typeof v === 'object' ? JSON.stringify(v) : String(v));
const when = (iso: string) => new Date(iso).toLocaleString('uz-UZ', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });

function Versions({ id }: { id: string }) {
  const { data = [] } = useActivityVersions(id);
  return (
    <div className="mt-2 space-y-2 border-l border-white/10 pl-3">
      {data.map((v, i) => (
        <div key={i} className="text-xs text-white/50">
          <span className="text-white/30">{when(v.at)} · {v.editedByName ?? '—'} — oldingi matn:</span>
          <p className="whitespace-pre-wrap">{[v.title, v.body].filter(Boolean).join(' — ')}</p>
        </div>
      ))}
    </div>
  );
}

function Row({ item, canEditId, onEdit, onDelete }: {
  item: TimelineItem; canEditId: string | null; onEdit: (i: TimelineItem) => void; onDelete: (i: TimelineItem) => void;
}) {
  const [showVersions, setShowVersions] = useState(false);
  let icon = <RefreshCw className="size-4" />;
  let content: React.ReactNode = null;

  if (item.type === 'activity') {
    const k = KIND_LABELS[item.kind] ?? KIND_LABELS.note; const Icon = k.icon;
    icon = <Icon className="size-4" />;
    content = (
      <>
        <p className="text-sm text-white"><span className="text-sky-300 font-medium">{k.label}</span>{item.title ? ` · ${item.title}` : ''}</p>
        {item.body && <p className="text-sm text-white/70 whitespace-pre-wrap mt-1">{item.body}</p>}
        {item.edited && item.activityId && (
          <button className="text-[11px] text-white/40 hover:text-white mt-1 inline-flex items-center gap-1" onClick={() => setShowVersions((s) => !s)}>
            <History className="size-3" /> tahrirlangan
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
        {d.from ? <>Bosqich: <span className="text-white/60">{d.from}</span> → <span className="font-medium">{d.to}</span></> : <>Bitim yaratildi: <span className="font-medium">{d.to}</span></>}
        {d.lostReason && <span className="text-red-300"> · sabab: {d.lostReason}</span>}
        {item.body && <span className="text-white/50"> · {item.body}</span>}
      </p>
    );
  } else {
    if (item.kind === 'create') { icon = <PlusCircle className="size-4" />; content = <p className="text-sm text-white">Yozuv yaratildi</p>; }
    else if (item.kind === 'delete') { icon = <Trash className="size-4" />; content = <p className="text-sm text-red-300">Yozuv o'chirildi</p>; }
    else if (item.kind === 'restore') { icon = <Undo2 className="size-4" />; content = <p className="text-sm text-white">Yozuv tiklandi</p>; }
    else {
      const d = (item.data ?? {}) as Record<string, { old: unknown; new: unknown }>;
      content = (
        <div className="space-y-1">
          {Object.entries(d).map(([f, v]) => (
            <p key={f} className="text-sm text-white/80">
              <span className="text-white/50">{FIELD_LABELS[f] ?? f}:</span> <span className="line-through text-white/40">{fmt(v.old)}</span> → <span className="text-white">{fmt(v.new)}</span>
            </p>
          ))}
        </div>
      );
    }
  }

  return (
    <div className="flex gap-3">
      <div className="size-8 shrink-0 rounded-full border border-white/10 bg-black/60 text-sky-400 flex items-center justify-center">{icon}</div>
      <div className="flex-1 min-w-0 pb-4">
        <div className="flex items-center justify-between gap-2">
          <span className="text-xs text-white/40">{item.actorName ?? 'Tizim'} · {when(item.at)}</span>
          {item.type === 'activity' && item.authorId === canEditId && (
            <span className="flex gap-1">
              <button className="text-white/40 hover:text-white p-1" aria-label="Tahrirlash" onClick={() => onEdit(item)}><Pencil className="size-3.5" /></button>
              <button className="text-white/40 hover:text-red-400 p-1" aria-label="O'chirish" onClick={() => onDelete(item)}><Trash2 className="size-3.5" /></button>
            </span>
          )}
        </div>
        {content}
      </div>
    </div>
  );
}

export function Timeline({ entity, id, allowActivities = true, canWrite = true }: { entity: TimelineEntity; id: string | undefined; allowActivities?: boolean; canWrite?: boolean }) {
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
    } catch (e: any) { setError(e?.response?.data?.title ?? 'Saqlab bo\'lmadi'); }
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
                    {KIND_LABELS[k].label}
                  </button>
                ))}
              </div>
            )}
            <input value={title} onChange={(e) => setTitle(e.target.value)} placeholder="Sarlavha (ixtiyoriy)" maxLength={200}
              className="w-full bg-black/40 border border-white/10 rounded-lg px-3 py-2 text-sm text-white" />
            <textarea value={body} onChange={(e) => setBody(e.target.value)} placeholder="Nima bo'ldi? Natija, kelishuv, keyingi qadam…" rows={3} maxLength={5000}
              className="w-full bg-black/40 border border-white/10 rounded-lg px-3 py-2 text-sm text-white" />
            {error && <p className="text-xs text-red-400">{error}</p>}
            <div className="flex justify-end gap-2">
              {editing && <Button variant="ghost" onClick={() => { setEditing(null); setTitle(''); setBody(''); }}>Bekor qilish</Button>}
              <Button onClick={save} disabled={(!title.trim() && !body.trim()) || m.create.isPending || m.update.isPending}>
                {editing ? 'Saqlash' : 'Qo\'shish'}
              </Button>
            </div>
          </CardContent>
        </Card>
      )}
      <Card className="glass-card border-white/10">
        <CardContent className="p-5">
          {isLoading && <p className="text-sm text-white/40">Yuklanmoqda…</p>}
          {!isLoading && data.length === 0 && <p className="text-sm text-white/40">Hozircha yozuv yo'q.</p>}
          {data.map((it, i) => (
            <Row key={`${it.type}-${it.at}-${i}`} item={it} canEditId={user?.id ?? null}
              onEdit={(x) => { setEditing(x); setTitle(x.title ?? ''); setBody(x.body ?? ''); }}
              onDelete={(x) => x.activityId && window.confirm('Bu yozuvni o\'chirasizmi?') && m.remove.mutate(x.activityId)} />
          ))}
        </CardContent>
      </Card>
    </div>
  );
}
