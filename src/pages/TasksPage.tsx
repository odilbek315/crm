import { TaskDescription } from '../components/RefName';
import React, { useState } from 'react';
import { DateInput } from '../components/DateInput';
import { FormModal, toBody, type FormValues } from '../components/FormModal';
import { useDeleteTask, type TaskData } from '../frontend/hooks/useTasks';
import { useMembers } from '../frontend/hooks/useOrgAdmin';
import { useAuth } from '../lib/core/auth/AuthContext';
import { apiErrorMessage } from '../lib/api';
import { useCan } from '../frontend/hooks/useCan';
import { Plus, Search, Loader2, Calendar, Clock, X } from 'lucide-react';
import { Card } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Input } from '../components/ui/input';
import { Badge } from '../components/ui/badge';
import { useTasks, useCreateTask, useUpdateTask } from '../frontend/hooks/useTasks';
import { useI18n } from '../lib/i18n';
import { useConfirm, useDialog, useToast } from '../components/ui/dialog';
import { TruncatedNotice } from '../components/TruncatedNotice';
import { useNewParam } from '../lib/useNewParam';
import { PersonLink } from '../components/PersonCard';

const TASK_STAGES = ['TODO', 'IN_PROGRESS', 'REVIEW', 'DONE'] as const;

export function TasksPage() {
  const can = useCan();
  const { t: tr } = useI18n();
  const [view, setView] = useState<'kanban' | 'list'>('kanban');
  const [searchQuery, setSearchQuery] = useState('');
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [formData, setFormData] = useState({
    title: '',
    description: '',
    status: 'TODO',
    priority: 'MEDIUM',
    dueDate: '',
    assigneeUserId: ''
  });
  const { activeOrgId } = useAuth();
  const { data: members = [] } = useMembers(activeOrgId);
  const assignees = members.filter((m) => m.status === 'active');
  const nameOf = (id?: string | null) => members.find((m) => m.userId === id)?.name;
  const [editing, setEditing] = useState<TaskData | null>(null);
  const removeTask = useDeleteTask();
  const confirm = useConfirm();
  const toast = useToast();
  const [createError, setCreateError] = useState('');
  const openCreate = () => { setCreateError(''); setIsModalOpen(true); };
  const closeCreate = () => setIsModalOpen(false);
  useNewParam(openCreate, can('tasks.write'));
  const createDialogRef = useDialog(closeCreate);

  // Fetch tasks and mutations
  const { data: tasks = [], isLoading, error } = useTasks();
  const createTaskMutation = useCreateTask();
  const updateTaskMutation = useUpdateTask();

  const filteredTasks = tasks.filter(t => 
    t.title.toLowerCase().includes(searchQuery.toLowerCase()) || 
    (t.description || '').toLowerCase().includes(searchQuery.toLowerCase())
  );

  const handleCreateTask = (e: React.FormEvent) => {
    e.preventDefault();
    if (!formData.title) return;

    setCreateError('');
    createTaskMutation.mutate(formData, {
      onError: (err) => setCreateError(apiErrorMessage(err)),
      onSuccess: () => {
        setIsModalOpen(false);
        setFormData({ title: '', description: '', status: 'TODO', priority: 'MEDIUM', dueDate: '', assigneeUserId: '' });
      }
    });
  };

  const handleUpdateStatus = (id: string, newStatus: string) => {
    updateTaskMutation.mutate({ id, data: { status: newStatus } }, {
      onError: (err) => toast.error(tr('tk.statusErr', { msg: apiErrorMessage(err) })),
    });
  };

  return (
    <div className="space-y-6 h-full flex flex-col">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4 shrink-0">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('tk.title')}</h1>
          <p className="text-muted-foreground mt-1 text-sm">{tr('tk.sub')}</p>
        </div>
        {can('tasks.write') && (<Button onClick={openCreate} data-testid="task-create" className="bg-sky-500/20 text-sky-300 border border-sky-500/30 hover:bg-sky-500/30 shadow-[0_0_15px_rgba(14,165,233,0.15)] cursor-pointer">
          <Plus className="size-4 mr-2" />
          {tr('tk.create')}
        </Button>)}
      </div>

      <div className="flex flex-col sm:flex-row gap-4 items-center shrink-0">
        <div className="relative flex-1 w-full max-w-sm">
          <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" aria-hidden="true" />
          <Input 
            placeholder={tr('tk.search')} aria-label={tr('tk.search')} 
            className="pl-9 bg-black/40 border-white/10 text-white placeholder:text-white/30 shadow-[inset_0_2px_4px_rgba(0,0,0,0.2)]"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
          />
        </div>
        <div className="glass-card flex rounded-lg p-1 ml-auto w-full sm:w-auto overflow-hidden">
          <button 
            onClick={() => setView('kanban')}
            className={`px-4 py-1.5 text-sm font-medium rounded-md transition-all cursor-pointer ${view === 'kanban' ? 'bg-white/10 text-white shadow-sm' : 'text-white/50 hover:text-white'}`}
          >
            {tr('ld.board')}
          </button>
          <button 
            onClick={() => setView('list')}
            className={`px-4 py-1.5 text-sm font-medium rounded-md transition-all cursor-pointer ${view === 'list' ? 'bg-white/10 text-white shadow-sm' : 'text-white/50 hover:text-white'}`}
          >
            {tr('ld.list')}
          </button>
        </div>
      </div>

      <TruncatedNotice path="/tasks" />
      {isLoading ? (
        <div className="flex h-80 items-center justify-center">
          <Loader2 className="size-8 animate-spin text-white/50" />
        </div>
      ) : error ? (
        <div className="p-12 text-center text-red-400">{tr('c.loadFailed')}</div>
      ) : view === 'kanban' ? (
        <div className="flex-1 overflow-x-auto custom-scrollbar pb-4 min-h-[500px]">
          <div className="flex gap-4 h-full min-w-max">
            {TASK_STAGES.map(stage => {
              const stageTasks = filteredTasks.filter(t => t.status === stage);
              return (
                <div key={stage} className="glass-card w-80 flex flex-col gap-3 rounded-2xl p-4 shrink-0 transition-all hover:bg-black/20">
                  <div className="flex items-center justify-between px-2 mb-2">
                    <h3 className="font-semibold text-sm tracking-wide text-white/80">{tr(`tk.st.${stage}`)}</h3>
                    <Badge variant="secondary" className="bg-white/10 text-white border-white/10">{stageTasks.length}</Badge>
                  </div>
                  <div className="flex flex-col gap-3 overflow-y-auto custom-scrollbar flex-1 pr-1">
                    {stageTasks.map(task => (
                      <TaskCard key={task.id} task={task} onStatusChange={handleUpdateStatus} onOpen={setEditing} assignee={nameOf(task.assigneeUserId)} />
                    ))}
                    {stageTasks.length === 0 && (
                      <div className="p-8 text-center text-xs text-white/50 border border-dashed border-white/10 rounded-xl">
                        {tr('tk.empty')}
                      </div>
                    )}
                  </div>
                </div>
              );
            })}
          </div>
        </div>
      ) : (
        <Card className="flex-1 overflow-hidden flex flex-col border-white/10 glass-card backdrop-blur-md">
          <div className="overflow-x-auto flex-1">
            <table className="w-full text-sm text-left">
              <thead className="text-xs text-white/50 uppercase bg-white/5 border-b border-white/10 sticky top-0 backdrop-blur-md">
                <tr>
                  <th className="px-6 py-4 font-medium">{tr('tk.col.task')}</th>
                  <th className="px-6 py-4 font-medium">{tr('c.status')}</th>
                  <th className="px-6 py-4 font-medium">{tr('tk.col.priority')}</th>
                  <th className="px-6 py-4 font-medium">{tr('tk.col.due')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {filteredTasks.map((task) => (
                  <tr key={task.id} className="hover:bg-white/[0.03] transition-colors group">
                    <td className="px-6 py-4">
                      <button type="button" disabled={!can('tasks.write')} onClick={() => setEditing(task)} className="font-medium text-white text-left enabled:hover:text-sky-300">{task.title}</button>
                      {task.assigneeUserId && <div className="text-[11px] text-white/40 mt-0.5"><PersonLink userId={task.assigneeUserId} name={nameOf(task.assigneeUserId)} size={16} /></div>}
                      <div className="text-xs text-white/50 mt-1 truncate max-w-xs">{task.description ? <TaskDescription text={task.description} /> : tr('tk.noDesc')}</div>
                    </td>
                    <td className="px-6 py-4">
                      <select 
                        className="bg-black/40 border border-white/10 rounded px-2 py-1 text-white text-xs"
                        value={task.status}
          aria-label={tr('tk.statusAria', { name: task.title })}
                        disabled={!can('tasks.write')}
                        onChange={e => handleUpdateStatus(task.id!, e.target.value)}
                      >
                        {TASK_STAGES.map(stage => (
                          <option key={stage} value={stage} className="bg-surface">{tr(`tk.st.${stage}`)}</option>
                        ))}
                      </select>
                    </td>
                    <td className="px-6 py-4">
                       <PriorityBadge priority={task.priority!} />
                    </td>
                    <td className="px-6 py-4 text-white/60 font-mono text-xs whitespace-nowrap">
                      {task.dueDate ? new Date(task.dueDate).toLocaleDateString() : tr('tk.noDue')}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>
      )}

      {/* Task Creation Modal */}
      {isModalOpen && (
        <div ref={createDialogRef} tabIndex={-1} role="dialog" aria-modal="true" aria-labelledby="task-modal-title" className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm outline-none">
          <Card className="w-full max-w-md max-h-[92vh] overflow-y-auto custom-scrollbar bg-surface border-white/10 shadow-2xl">
            <div className="p-6 border-b border-white/10 flex justify-between items-center">
              <h2 id="task-modal-title" className="text-xl font-bold text-white">{tr('tk.modal')}</h2>
              <Button variant="ghost" size="icon" onClick={closeCreate} aria-label={tr('sl.close')} className="text-white/60 hover:text-white rounded-full">✕</Button>
            </div>
            <form onSubmit={handleCreateTask} className="p-6 space-y-4">
              <div>
                <label htmlFor="tk-title" className="block text-xs text-white/70 mb-1 font-medium font-mono">{tr('tk.f.title')}</label>
                <Input id="tk-title" data-autofocus required value={formData.title} onChange={e => setFormData({...formData, title: e.target.value})} className="bg-white/5 border-white/10 text-white placeholder:text-white/30" />
              </div>
              <div>
                <label htmlFor="tk-desc" className="block text-xs text-white/70 mb-1 font-medium font-mono">{tr('tk.f.desc')}</label>
                <textarea id="tk-desc"
                  value={formData.description} 
                  onChange={e => setFormData({...formData, description: e.target.value})} 
                  className="w-full h-20 px-3 py-2 rounded-md bg-white/5 border border-white/10 text-white text-sm placeholder:text-white/30 focus:outline-none"
                />
              </div>
              <div className="grid grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs text-white/70 mb-1 font-medium font-mono">{tr('tk.col.priority')}</label>
                  <select 
                    className="w-full h-10 px-3 py-2 rounded-md bg-white/5 border border-white/10 text-white text-sm"
                    value={formData.priority}
                    onChange={e => setFormData({...formData, priority: e.target.value})}
                  >
                    <option value="LOW" className="bg-surface">{tr('tk.pr.LOW')}</option>
                    <option value="MEDIUM" className="bg-surface">{tr('tk.pr.MEDIUM')}</option>
                    <option value="HIGH" className="bg-surface">{tr('tk.pr.HIGH')}</option>
                  </select>
                </div>
                <div>
                  <label className="block text-xs text-white/70 mb-1 font-medium font-mono">{tr('tk.col.due')}</label>
                  <DateInput value={formData.dueDate} onChange={(v) => setFormData({...formData, dueDate: v})} className="flex h-9 w-full rounded-md border border-input bg-transparent px-3 py-1 text-sm shadow-sm transition-colors placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-ring disabled:cursor-not-allowed disabled:opacity-50 bg-white/5 border-white/10 text-white" />
                </div>
              </div>
              <div>
                <label className="block text-xs text-white/70 mb-1 font-medium font-mono">{tr('tk.f.assignee')}</label>
                <select className="w-full h-10 px-3 py-2 rounded-md bg-white/5 border border-white/10 text-white text-sm"
                  value={formData.assigneeUserId} onChange={e => setFormData({...formData, assigneeUserId: e.target.value})}>
                  <option value="" className="bg-surface">{tr('tk.noAssignee')}</option>
                  {assignees.map((m) => <option key={m.userId} value={m.userId} className="bg-surface">{m.name}</option>)}
                </select>
              </div>
              {createError && <p role="alert" className="text-sm text-red-300">{createError}</p>}
              <div className="flex justify-end gap-2 mt-6">
                <Button type="button" variant="ghost" onClick={closeCreate} className="text-white hover:bg-white/5">{tr('c.cancel')}</Button>
                <Button 
                  type="submit" 
                  disabled={createTaskMutation.isPending} 
                  className="bg-sky-500 hover:bg-sky-600 text-white cursor-pointer"
                >
                  {createTaskMutation.isPending ? tr('c.saving') : tr('tk.create')}
                </Button>
              </div>
            </form>
          </Card>
        </div>
      )}

      {editing && (
        <FormModal
          title={tr('tk.edit')}
          initial={{ title: editing.title, description: editing.description ?? '', priority: editing.priority ?? 'MEDIUM',
            dueDate: editing.dueDate ? new Date(editing.dueDate).toLocaleDateString('en-CA') : '', assigneeUserId: editing.assigneeUserId ?? '' }}
          fields={[
            { name: 'title', label: tr('tk.f.title'), required: true, maxLength: 300 },
            { name: 'description', label: tr('tk.f.desc'), type: 'textarea' },
            { name: 'priority', label: tr('tk.col.priority'), type: 'select', options: ['LOW', 'MEDIUM', 'HIGH'].map((p) => ({ value: p, label: tr(`tk.pr.${p}`) })) },
            { name: 'dueDate', label: tr('tk.col.due'), type: 'date' },
            { name: 'assigneeUserId', label: tr('tk.f.assignee'), type: 'select', options: [{ value: '', label: tr('tk.noAssignee') }, ...assignees.map((m) => ({ value: m.userId, label: m.name }))] },
          ]}
          onSubmit={(v: FormValues) => updateTaskMutation.mutateAsync({ id: editing.id!, data: toBody(v, [], true) as Partial<TaskData> })}
          onClose={() => setEditing(null)}
          extraAction={can('tasks.delete') ? { label: tr('c.delete'), onClick: async () => {
            if (!(await confirm({ message: tr('c.deleteConfirm', { name: editing.title }), danger: true }))) return;
            removeTask.mutate(editing.id!, { onSuccess: () => setEditing(null), onError: (e) => toast.error(apiErrorMessage(e)) });
          } } : undefined}
        />
      )}
    </div>
  );
}

function PriorityBadge({ priority }: { priority: string }) {
  const { t: tr } = useI18n();
  const colors: Record<string, string> = {
    LOW: 'text-emerald-400 bg-emerald-400/10 border-emerald-400/20',
    MEDIUM: 'text-amber-400 bg-amber-400/10 border-amber-400/20',
    HIGH: 'text-red-400 bg-red-400/10 border-red-400/20',
  };
  
  return (
    <span className={`px-2 py-0.5 rounded text-xs border ${colors[priority] || colors.MEDIUM}`}>
      {tr(`tk.pr.${priority}`)}
    </span>
  );
}

function TaskCard({ task, onStatusChange, onOpen, assignee }: { task: any; onStatusChange: (id: string, newStatus: string) => void; onOpen: (task: TaskData) => void; assignee?: string }) {
  const { t: tr } = useI18n();
  const can = useCan();
  return (
    <div className="p-4 rounded-xl bg-black/40 border border-white/5 outline outline-1 outline-transparent hover:outline-white/20 hover:bg-black/60 transition-all cursor-pointer group shadow-[inset_0_1px_1px_rgba(255,255,255,0.05)]">
      <div className="flex justify-between items-start mb-2">
        <PriorityBadge priority={task.priority} />
        <select 
          className="bg-transparent border border-white/10 rounded px-1.5 py-0.5 text-white/60 text-[11px] cursor-pointer hover:bg-white/5"
          value={task.status}
          aria-label={tr('tk.statusAria', { name: task.title })}
          disabled={!can('tasks.write')}
          onChange={e => onStatusChange(task.id!, e.target.value)}
        >
          {TASK_STAGES.map(stage => (
            <option key={stage} value={stage} className="bg-surface">{tr(`tk.st.${stage}`)}</option>
          ))}
        </select>
      </div>
      
      <h4 className="font-semibold text-white text-sm group-hover:text-sky-300 transition-colors mb-1">
        <button type="button" disabled={!can('tasks.write')} onClick={() => onOpen(task)} className="text-left">{task.title}</button>
      </h4>
      <p className="text-xs text-white/50 mt-0.5 line-clamp-2">{task.description ? <TaskDescription text={task.description} /> : tr('tk.noDesc')}</p>
      
      <div className="flex items-center justify-between mt-4 border-t border-white/10 pt-3">
        <div className="flex gap-2 items-center text-white/40">
           <Clock className="size-3" />
           <span className="text-[11px] font-mono">{task.dueDate ? new Date(task.dueDate).toLocaleDateString() : tr('tk.dueNA')}</span>
        </div>
        {assignee && task.assigneeUserId && <span className="text-[11px] text-white/50 max-w-[130px] min-w-0"><PersonLink userId={task.assigneeUserId} name={assignee} size={16} /></span>}
      </div>
    </div>
  );
}

export default TasksPage;
