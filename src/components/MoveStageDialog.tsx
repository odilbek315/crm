import React, { useState } from 'react';
import { dataLabel } from '../lib/i18n-util';
import { Button } from './ui/button';
import { Modal } from './ui/dialog';
import { apiErrorMessage } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useLossReasons, useMoveDeal, type StageKind } from '../frontend/hooks/usePipelines';

const field = 'w-full p-2.5 rounded-md bg-white/5 border border-white/10 text-white text-sm placeholder:text-white/30 focus:outline-none focus:border-indigo-500';

/** Bitimni boshqa bosqichga o'tkazish: izoh, "yutqazildi" bo'lsa sabab majburiy. Kanban (sudrash yoki tanlash) va bitim sahifasi uchun umumiy. */
export function MoveStageDialog({ deal, stage, onClose, onDone }: {
  deal: { id: string; title: string; stage: string };
  stage: { id: string; name: string; kind: StageKind };
  onClose: () => void;
  onDone?: () => void;
}) {
  const { t: tr } = useI18n();
  const { activeOrgId } = useAuth();
  const { data: reasons = [] } = useLossReasons(activeOrgId);
  const moveDeal = useMoveDeal();
  const [notes, setNotes] = useState('');
  const [lostReasonId, setLostReasonId] = useState('');
  const [lostNote, setLostNote] = useState('');
  const lost = stage.kind === 'lost';

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    moveDeal.mutate({
      id: deal.id, stageId: stage.id, notes: notes.trim() || undefined,
      lostReasonId: lost ? lostReasonId : undefined, lostNote: lost ? lostNote.trim() || undefined : undefined,
    }, { onSuccess: () => { onDone?.(); onClose(); } });
  };

  return (
    <Modal title={tr('sl.moveTitle')} onClose={onClose}>
      <form onSubmit={submit} className="p-5 space-y-4" data-testid="move-stage-form">
        <p className="text-sm text-white/60">{tr('sl.moveText', { title: deal.title, from: dataLabel(tr, deal.stage), to: dataLabel(tr, stage.name) })}</p>
        {lost && (
          <>
            <div>
              <label className="block text-xs text-white/70 mb-1 font-medium" htmlFor="lost-reason">{tr('sl.lostReason')}</label>
              <select id="lost-reason" required value={lostReasonId} onChange={(e) => setLostReasonId(e.target.value)} className={field}>
                <option value="">{tr('sl.pickReason')}</option>
                {reasons.map((r) => <option key={r.id} value={r.id}>{dataLabel(tr, r.name)}</option>)}
              </select>
            </div>
            <div>
              <label className="block text-xs text-white/70 mb-1 font-medium" htmlFor="lost-note">{tr('sl.extraNote')}</label>
              <textarea id="lost-note" maxLength={1000} value={lostNote} onChange={(e) => setLostNote(e.target.value)} className={`${field} h-16`} />
            </div>
          </>
        )}
        <div>
          <label className="block text-xs text-white/70 mb-1 font-medium" htmlFor="move-notes">{tr('sl.notes')}</label>
          <textarea id="move-notes" maxLength={2000} value={notes} onChange={(e) => setNotes(e.target.value)} placeholder={tr('sl.notesPh')} className={`${field} h-20`} />
        </div>
        {moveDeal.error && <p role="alert" className="text-sm text-red-300">{apiErrorMessage(moveDeal.error)}</p>}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={onClose} className="text-white hover:bg-white/5">{tr('c.cancel')}</Button>
          <Button type="submit" disabled={moveDeal.isPending} className="bg-indigo-500 hover:bg-indigo-600 text-white cursor-pointer">{moveDeal.isPending ? tr('sl.saving') : tr('sl.moveBtn')}</Button>
        </div>
      </form>
    </Modal>
  );
}

/** Bosqich tanlash ro'yxati (kanban kartasida va bitim sahifasida): sichqonchasiz, klaviatura/teginish bilan o'tkazish. */
export function StagePicker({ stages, currentId, onPick, id, className, testId }: {
  stages: { id: string; name: string }[];
  currentId: string;
  onPick: (stageId: string) => void;
  id?: string;
  className?: string;
  testId?: string;
}) {
  const { t: tr } = useI18n();
  return (
    <select id={id} value={currentId} aria-label={tr('sl.moveTo')} data-testid={testId}
      onClick={(e) => e.stopPropagation()} onKeyDown={(e) => e.stopPropagation()}
      onChange={(e) => { if (e.target.value !== currentId) onPick(e.target.value); }}
      className={className ?? 'w-full h-8 rounded-md bg-black/40 border border-white/10 text-white/80 text-xs px-2'}>
      {stages.map((s) => <option key={s.id} value={s.id} className="bg-surface">{dataLabel(tr, s.name)}</option>)}
    </select>
  );
}
