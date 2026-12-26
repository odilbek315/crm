import React, { useState } from 'react';
import { dataLabel } from '../../lib/i18n-util';
import { Plus, Trash2 } from 'lucide-react';
import { api } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useMembers } from '../../frontend/hooks/useOrgAdmin';
import { usePipelines } from '../../frontend/hooks/usePipelines';
import { useLeadSources } from '../../frontend/hooks/useLeadSources';
import { useFeature } from '../../frontend/hooks/useBilling';
import {
  AutomationRule, RuleAction, RuleCondition, useAutomationMeta, useAutomationMutation, useAutomationRules, useAutomationRuns,
} from '../../frontend/hooks/useAutomation';
import { Section, Notice, selectClass, inputClass, btnPrimary, btnGhost, btnDanger } from './ui';
import { askConfirm } from '../../components/ui/dialog';

const STATUSES: Record<string, string[]> = {
  lead: ['New', 'Contacted', 'Qualified', 'Proposal Sent', 'Negotiation', 'Won', 'Lost', 'Unqualified'],
  customer: ['Active', 'Inactive', 'Lead', 'Churned'],
};
const NO_VALUE = ['empty', 'not_empty'];

function blankAction(type: RuleAction['type']): RuleAction {
  switch (type) {
    case 'create_task': return { type, title: '', dueInHours: 24, priority: 'MEDIUM', assignee: 'owner' };
    case 'assign': return { type, userIds: [] };
    case 'set_status': return { type, value: '' };
    case 'notify': return { type, text: '', to: 'owner' };
    default: return { type, text: '' };
  }
}

/** Qoida: hodisa → shartlar (hammasi) → amallar. Server qoidani to'liq tekshiradi; bu yerda faqat qulay forma. */
function RuleEditor({ initial, onDone }: { initial?: AutomationRule; onDone: () => void }) {
  const { t } = useI18n();
  const { activeOrgId } = useAuth();
  const { data: meta } = useAutomationMeta();
  const { data: members = [] } = useMembers(activeOrgId);
  const { data: pipelines = [] } = usePipelines(activeOrgId);
  const { data: sources = [] } = useLeadSources();
  const [name, setName] = useState(initial?.name ?? '');
  const [trigger, setTrigger] = useState(initial?.trigger ?? 'lead.created');
  const [conds, setConds] = useState<RuleCondition[]>(initial?.conditions ?? []);
  const [acts, setActs] = useState<RuleAction[]>(initial?.actions ?? [blankAction('create_task')]);
  const save = useAutomationMutation(async () => {
    const body = { name, trigger, conditions: conds, actions: acts };
    return initial ? api.patch(`/automation/rules/${initial.id}`, body) : api.post('/automation/rules', body);
  });
  const entity = trigger.split('.')[0];
  const fields = meta?.fields[trigger] ?? [];
  const stages = pipelines.flatMap((p) => p.stages.map((s) => ({ id: s.id, label: `${dataLabel(t, p.name)} → ${dataLabel(t, s.name)}` })));
  const actionTypes = (meta?.actions ?? []).filter((a) =>
    !(a === 'assign' && !['lead', 'customer', 'deal'].includes(entity)) &&
    !(a === 'set_status' && !STATUSES[entity]) &&
    !(a === 'send_sms' && entity === 'invoice'));
  const setC = (i: number, p: Partial<RuleCondition>) => setConds(conds.map((c, j) => (j === i ? { ...c, ...p } : c)));
  const setA = (i: number, p: Partial<RuleAction>) => setActs(acts.map((a, j) => (j === i ? { ...a, ...p } : a)));

  const valueInput = (c: RuleCondition, i: number) => {
    if (NO_VALUE.includes(c.op)) return null;
    const common = { 'aria-label': t('au.value'), value: c.value ?? '', onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setC(i, { value: e.target.value }) };
    if (c.field === 'owner_user_id' || c.field === 'user_id')
      return <select className={selectClass} {...common}><option value="">—</option>{members.map((m) => <option key={m.userId} value={m.userId}>{m.name}</option>)}</select>;
    if (c.field === 'stage_id' || c.field === 'previous_stage_id')
      return <select className={selectClass} {...common}><option value="">—</option>{stages.map((s) => <option key={s.id} value={s.id}>{s.label}</option>)}</select>;
    if (c.field === 'pipeline_id')
      return <select className={selectClass} {...common}><option value="">—</option>{pipelines.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</select>;
    if (c.field === 'source' && entity === 'lead')
      return <select className={selectClass} {...common}><option value="">—</option>{sources.map((s) => <option key={s.code} value={s.code}>{s.name}</option>)}</select>;
    if (c.field === 'status' && STATUSES[entity])
      return <select className={selectClass} {...common}><option value="">—</option>{STATUSES[entity].map((s) => <option key={s} value={s}>{s}</option>)}</select>;
    return <input className={inputClass} maxLength={200} {...common} />;
  };
  const who = (value: string | undefined, onChange: (v: string) => void, label: string) => (
    <select aria-label={label} className={selectClass} value={value ?? 'owner'} onChange={(e) => onChange(e.target.value)}>
      <option value="owner">{t('au.recordOwner')}</option>
      {members.map((m) => <option key={m.userId} value={m.userId}>{m.name}</option>)}
    </select>
  );

  return (
    <div className="rounded-lg border border-sky-500/20 bg-sky-500/5 p-4 space-y-4" data-testid="rule-editor">
      <Notice error={save.error} />
      <div className="flex flex-wrap gap-2 items-center">
        <input aria-label={t('au.name')} placeholder={t('au.name')} className={`${inputClass} flex-1 min-w-48`} maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
        <select aria-label={t('au.trigger')} className={selectClass} value={trigger}
          onChange={(e) => { setTrigger(e.target.value); setConds([]); setActs([blankAction('notify')]); }}>
          {(meta?.triggers ?? []).map((x) => <option key={x} value={x}>{t(`au.tr.${x}`)}</option>)}
        </select>
      </div>

      <div className="space-y-2">
        <p className="text-xs text-white/60">{t('au.conditions')}</p>
        {conds.map((c, i) => (
          <div key={i} className="flex flex-wrap gap-2 items-center">
            <select aria-label={t('au.field')} className={selectClass} value={c.field} onChange={(e) => setC(i, { field: e.target.value, value: '' })}>
              {fields.map((f) => <option key={f} value={f}>{t(`au.f.${f}`)}</option>)}
            </select>
            <select aria-label={t('au.op')} className={selectClass} value={c.op} onChange={(e) => setC(i, { op: e.target.value })}>
              {(meta?.ops ?? []).map((o) => <option key={o} value={o}>{t(`au.op.${o}`)}</option>)}
            </select>
            {valueInput(c, i)}
            <button type="button" className={btnGhost} aria-label={t('c.delete')} onClick={() => setConds(conds.filter((_, j) => j !== i))}><Trash2 className="size-3.5" /></button>
          </div>
        ))}
        {conds.length < 10 && fields.length > 0 && (
          <button type="button" className={btnGhost} onClick={() => setConds([...conds, { field: fields[0], op: 'eq', value: '' }])}>
            <Plus className="size-3.5 inline mr-1" />{t('au.addCondition')}
          </button>
        )}
        {conds.length === 0 && <p className="text-xs text-white/40">{t('au.always')}</p>}
      </div>

      <div className="space-y-2">
        <p className="text-xs text-white/60">{t('au.actions')}</p>
        {acts.map((a, i) => (
          <div key={i} className="flex flex-wrap gap-2 items-center rounded border border-white/10 p-2">
            <select aria-label={t('au.actionType')} className={selectClass} value={a.type} onChange={(e) => setActs(acts.map((x, j) => (j === i ? blankAction(e.target.value as RuleAction['type']) : x)))}>
              {actionTypes.map((x) => <option key={x} value={x}>{t(`au.a.${x}`)}</option>)}
            </select>
            {a.type === 'create_task' && (<>
              <input aria-label={t('au.taskTitle')} placeholder={t('au.taskTitle')} className={`${inputClass} flex-1 min-w-48`} maxLength={200} value={a.title ?? ''} onChange={(e) => setA(i, { title: e.target.value })} />
              <label className="text-xs text-white/60 flex items-center gap-1">{t('au.dueIn')}
                <input type="number" min={0} max={720} className={`${inputClass} w-20`} value={a.dueInHours ?? 24} onChange={(e) => setA(i, { dueInHours: Number(e.target.value) })} />
              </label>
              <select aria-label={t('au.priority')} className={selectClass} value={a.priority} onChange={(e) => setA(i, { priority: e.target.value as RuleAction['priority'] })}>
                {(['LOW', 'MEDIUM', 'HIGH'] as const).map((p) => <option key={p} value={p}>{t(`au.p.${p}`)}</option>)}
              </select>
              {who(a.assignee, (v) => setA(i, { assignee: v }), t('au.assignee'))}
            </>)}
            {a.type === 'assign' && (
              <div className="flex flex-wrap gap-2" aria-label={t('au.pool')}>
                {members.filter((m) => m.status === 'active').map((m) => (
                  <label key={m.userId} className="text-xs text-white/70 flex items-center gap-1">
                    <input type="checkbox" checked={a.userIds?.includes(m.userId) ?? false}
                      onChange={(e) => setA(i, { userIds: e.target.checked ? [...(a.userIds ?? []), m.userId] : (a.userIds ?? []).filter((u) => u !== m.userId) })} />{m.name}
                  </label>
                ))}
              </div>
            )}
            {a.type === 'set_status' && (
              <select aria-label={t('au.status')} className={selectClass} value={a.value ?? ''} onChange={(e) => setA(i, { value: e.target.value })}>
                <option value="">—</option>{(STATUSES[entity] ?? []).map((s) => <option key={s} value={s}>{s}</option>)}
              </select>
            )}
            {(a.type === 'notify' || a.type === 'send_sms') && (
              <input aria-label={t('au.text')} placeholder={t(a.type === 'notify' ? 'au.notifyText' : 'au.smsText')} className={`${inputClass} flex-1 min-w-48`}
                maxLength={a.type === 'notify' ? 300 : 480} value={a.text ?? ''} onChange={(e) => setA(i, { text: e.target.value })} />
            )}
            {a.type === 'notify' && who(a.to, (v) => setA(i, { to: v }), t('au.to'))}
            <button type="button" className={btnGhost} aria-label={t('c.delete')} onClick={() => setActs(acts.filter((_, j) => j !== i))}><Trash2 className="size-3.5" /></button>
          </div>
        ))}
        {acts.length < 10 && (
          <button type="button" className={btnGhost} onClick={() => setActs([...acts, blankAction(actionTypes.includes('notify') ? 'notify' : 'create_task')])}>
            <Plus className="size-3.5 inline mr-1" />{t('au.addAction')}
          </button>
        )}
        <p className="text-xs text-white/40">{t('au.placeholders')}</p>
      </div>

      <div className="flex gap-2 justify-end">
        <button type="button" className={btnGhost} onClick={onDone}>{t('c.cancel')}</button>
        <button type="button" className={btnPrimary} disabled={!name.trim() || acts.length === 0 || save.isPending} onClick={() => save.mutate(undefined as never, { onSuccess: onDone })}>{t('c.save')}</button>
      </div>
    </div>
  );
}

export function AutomationTab() {
  const { t } = useI18n();
  const has = useFeature();
  const { data: rules = [] } = useAutomationRules();
  const { data: runs = [] } = useAutomationRuns();
  const [editing, setEditing] = useState<AutomationRule | 'new' | null>(null);
  const toggle = useAutomationMutation(async (r: AutomationRule) => api.patch(`/automation/rules/${r.id}`, { enabled: !r.enabled }));
  const remove = useAutomationMutation(async (id: string) => api.delete(`/automation/rules/${id}`));

  return (
    <div className="space-y-6">
      <Section title={t('au.title')} hint={t('au.hint')}>
        {!has('automation') && <p className="text-sm text-amber-300" role="status">{t('au.noPlan')}</p>}
        <Notice error={toggle.error ?? remove.error} />
        {editing === null && has('automation') && (
          <button type="button" className={btnPrimary} onClick={() => setEditing('new')}><Plus className="size-4 inline mr-1" />{t('au.new')}</button>
        )}
        {editing === 'new' && <RuleEditor onDone={() => setEditing(null)} />}
        <ul className="space-y-2" data-testid="rules">
          {rules.map((r) => editing !== 'new' && editing?.id === r.id
            ? <li key={r.id}><RuleEditor initial={r} onDone={() => setEditing(null)} /></li>
            : (
              <li key={r.id} className="flex flex-wrap items-center gap-3 rounded-lg border border-white/10 p-3" data-testid={`rule-${r.name}`}>
                <label className="flex items-center gap-2">
                  <input type="checkbox" aria-label={t('au.enabled')} checked={r.enabled} onChange={() => toggle.mutate(r)} />
                  <span className={r.enabled ? 'text-white' : 'text-white/40'}>{r.name}</span>
                </label>
                <span className="text-xs text-white/50">{t(`au.tr.${r.trigger}`)} · {r.conditions.length} {t('au.condShort')} · {r.actions.map((a) => t(`au.a.${a.type}`)).join(', ')}</span>
                <span className="text-xs text-white/40 ml-auto">{t('au.runs', { n: String(r.runCount) })}</span>
                <button type="button" className={btnGhost} onClick={() => setEditing(r)}>{t('c.edit')}</button>
                <button type="button" className={btnDanger} aria-label={t('au.deleteAria', { name: r.name })} onClick={() => void askConfirm({ message: t('au.deleteConfirm', { name: r.name }), danger: true }).then((ok) => ok && remove.mutate(r.id))}><Trash2 className="size-3.5" /></button>
              </li>
            ))}
          {rules.length === 0 && <li className="text-sm text-white/40">{t('au.empty')}</li>}
        </ul>
      </Section>

      <Section title={t('au.log')} hint={t('au.logHint')}>
        <table className="w-full text-xs" data-testid="automation-runs">
          <tbody>
            {runs.slice(0, 50).map((r) => (
              <tr key={r.id} className="border-t border-white/5">
                <td className="py-1.5 pr-2 text-white/50 whitespace-nowrap">{new Date(r.at).toLocaleString()}</td>
                <td className="py-1.5 pr-2 text-white/80">{r.rule}</td>
                <td className={`py-1.5 pr-2 ${r.status === 'ok' ? 'text-emerald-300' : r.status === 'error' ? 'text-rose-300' : 'text-white/40'}`}>{t(`au.s.${r.status}`)}</td>
                <td className="py-1.5 text-white/60">{r.message}</td>
              </tr>
            ))}
            {runs.length === 0 && <tr><td className="text-white/40 py-2">{t('au.noRuns')}</td></tr>}
          </tbody>
        </table>
      </Section>
    </div>
  );
}
