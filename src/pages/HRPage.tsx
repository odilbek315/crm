import React, { useState } from 'react';
import { FormModal, toBody, type FormValues } from '../components/FormModal';
import { useCreateEmployee, useDeleteEmployee, useUpdateEmployee, type EmployeeData } from '../frontend/hooks/useEmployees';
import { apiErrorMessage } from '../lib/api';
import { useCan } from '../frontend/hooks/useCan';
import { Plus, Search, Filter, Loader2, Briefcase, Calendar, Pencil, Trash2 } from 'lucide-react';
import { Card, CardContent } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Input } from '../components/ui/input';
import { Badge } from '../components/ui/badge';
import { useEmployees } from '../frontend/hooks/useEmployees';
import { useI18n } from '../lib/i18n';
import { tv } from '../lib/i18n-util';
import { askConfirm, toastError } from '../components/ui/dialog';
import { TruncatedNotice } from '../components/TruncatedNotice';

export function HRPage() {
  const can = useCan();
  const { t: tr } = useI18n();
  const [searchQuery, setSearchQuery] = useState('');

  // Fetch employees
  const { data: employees = [], isLoading, error } = useEmployees();
  const create = useCreateEmployee();
  const update = useUpdateEmployee();
  const remove = useDeleteEmployee();
  const [editing, setEditing] = useState<EmployeeData | 'new' | null>(null);

  const save = (v: FormValues) => {
    const body = toBody(v) as unknown as EmployeeData;
    return editing === 'new' || !editing ? create.mutateAsync(body) : update.mutateAsync({ id: editing.id!, data: body });
  };

  const filteredEmployees = employees.filter(e => 
    e.name.toLowerCase().includes(searchQuery.toLowerCase()) || 
    (e.department || '').toLowerCase().includes(searchQuery.toLowerCase())
  );

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('hr.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{tr('hr.sub')}</p>
        </div>
        <div className="flex gap-2">
          {can('employees.write') && (<Button onClick={() => setEditing('new')} className="bg-purple-500/20 text-purple-300 border border-purple-500/30 hover:bg-purple-500/30 shadow-[0_0_15px_rgba(168,85,247,0.15)] cursor-pointer">
            <Plus className="size-4 mr-2" />
            {tr('hr.add')}
          </Button>)}
        </div>
      </div>

      <TruncatedNotice path="/employees" />
      <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-4 gap-6 mb-6">
        {[
          { title: tr('hr.total'), value: String(employees.length), icon: Briefcase, color: 'text-purple-400' },
          { title: tr('hr.depts'), value: String(new Set(employees.map((e) => e.department).filter(Boolean)).size), icon: Filter, color: 'text-indigo-400' },
          // Bo'sh lavozim / davomat ma'lumoti tizimda yo'q — o'rniga mavjud holatlardan hisoblanadi
          { title: tr('hr.activeCount'), value: String(employees.filter((e) => (e.status ?? 'Active') === 'Active').length), icon: Search, color: 'text-sky-400' },
          { title: tr('hr.onLeave'), value: String(employees.filter((e) => e.status === 'On Leave').length), icon: Calendar, color: 'text-emerald-400' }
        ].map((stat, i) => (
          <Card key={i} className="glass-card border-white/10 backdrop-blur-md hover:bg-white/5 transition-colors">
             <CardContent className="p-6">
               <div className="flex justify-between items-center mb-4">
                 <p className="text-sm font-medium text-white/50">{stat.title}</p>
                 <stat.icon className={`size-4 ${stat.color}`} aria-hidden="true" />
               </div>
               <p className="text-3xl font-display font-bold text-white">{stat.value}</p>
             </CardContent>
          </Card>
        ))}
      </div>

      <Card className="flex flex-col min-h-[600px] overflow-hidden border-white/10 glass-card backdrop-blur-md">
        <div className="p-4 border-b border-white/10 flex flex-col sm:flex-row gap-4 items-center bg-white/[0.02]">
          <div className="relative flex-1 w-full max-w-sm">
            <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" />
            <Input 
              placeholder={tr('hr.search')} 
              className="pl-9 bg-black/40 border-white/10 text-white"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
            />
          </div>
        </div>
        
        <div className="flex-1 overflow-x-auto custom-scrollbar">
          {isLoading ? (
            <div className="flex h-60 items-center justify-center">
              <Loader2 className="size-8 animate-spin text-white/50" />
            </div>
          ) : error ? (
            <div className="p-12 text-center text-red-400">{tr('hr.loadErr')}</div>
          ) : (
            <table className="w-full text-sm text-left whitespace-nowrap">
              <thead className="text-xs text-white/50 uppercase border-b border-white/10 bg-black/40 sticky top-0 backdrop-blur-md z-10">
                <tr>
                  <th className="px-6 py-5 font-medium">{tr('hr.employee')}</th>
                  <th className="px-6 py-5 font-medium">{tr('hr.dept')}</th>
                  <th className="px-6 py-5 font-medium">{tr('hr.role')}</th>
                  <th className="px-6 py-5 font-medium">{tr('c.status')}</th>
                  <th className="px-6 py-5 font-medium text-right">{tr('c.actions')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {filteredEmployees.map((employee) => (
                  <tr key={employee.id} className="hover:bg-white/[0.05] transition-colors group cursor-pointer">
                    <td className="px-6 py-4">
                      <div className="flex items-center gap-3">
                        <div className="size-10 rounded-full bg-gradient-to-br from-white/10 to-white/5 flex items-center justify-center font-display font-bold text-white shadow-inner border border-white/10">
                          {employee.name.substring(0, 2).toUpperCase()}
                        </div>
                        <div>
                          <div className="font-medium text-white group-hover:text-purple-300 transition-colors">{employee.name}</div>
                          <div className="text-xs text-white/50 flex items-center mt-1">
                            {employee.email}
                          </div>
                        </div>
                      </div>
                    </td>
                    <td className="px-6 py-4 text-white/70">
                      <span className="bg-white/5 px-2.5 py-1 rounded border border-white/10">{employee.department || tr('hr.noDept')}</span>
                    </td>
                    <td className="px-6 py-4 text-white/70">
                      {employee.role || tr('ap2.employee')}
                    </td>
                    <td className="px-6 py-4">
                      <Badge variant={employee.status === 'Active' ? 'success' : 'secondary'} className="bg-opacity-10 text-emerald-400 border border-emerald-400/20">
                        {tv(tr, 'cs.', employee.status)}
                      </Badge>
                    </td>
                    <td className="px-6 py-4 text-right">
                      {can('employees.write') && <Button variant="ghost" size="icon" aria-label={tr('c.edit')} onClick={() => setEditing(employee)}><Pencil className="size-4 text-white/60" /></Button>}
                      {can('employees.delete') && <Button variant="ghost" size="icon" aria-label={tr('c.delete')}
                        onClick={() => void askConfirm({ message: tr('c.deleteConfirm', { name: employee.name }), danger: true }).then((ok) => ok && remove.mutate(employee.id!, { onError: (e) => toastError(apiErrorMessage(e)) }))}><Trash2 className="size-4 text-white/60" /></Button>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {!isLoading && filteredEmployees.length === 0 && (
            <div className="p-12 text-center text-white/50">
              {tr('hr.none')}
            </div>
          )}
        </div>
      </Card>

      {editing && (
        <FormModal
          title={editing === 'new' ? tr('hr.add') : tr('hr.edit')}
          initial={editing === 'new' ? { status: 'Active' } : {
            name: editing.name, email: editing.email, department: editing.department ?? '', role: editing.role ?? '', status: editing.status ?? 'Active',
          }}
          fields={[
            { name: 'name', label: tr('lp.fullName'), required: true },
            { name: 'email', label: tr('c.email'), type: 'email', required: true },
            { name: 'department', label: tr('hr.dept'), maxLength: 100 },
            { name: 'role', label: tr('hr.role'), maxLength: 100 },
            { name: 'status', label: tr('c.status'), type: 'select', options: ['Active', 'On Leave', 'Terminated'].map((s) => ({ value: s, label: tv(tr, 'cs.', s) })) },
          ]}
          onSubmit={save}
          onClose={() => setEditing(null)}
        />
      )}
    </div>
  );
}

export default HRPage;
