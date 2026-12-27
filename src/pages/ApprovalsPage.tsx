import React, { useState } from 'react';
import { useAuth } from '../lib/core/auth/AuthContext';
import { FormModal, toBody } from '../components/FormModal';
import { useCreateApproval, type ApprovalData } from '../frontend/hooks/useApprovals';
import { useCan } from '../frontend/hooks/useCan';
import { Card } from '../components/ui/card';
import { CheckCircle, XCircle, FileText, Loader2, Plus } from 'lucide-react';
import { Button } from '../components/ui/button';
import { Badge } from '../components/ui/badge';
import { useApprovals, useUpdateApprovalStatus } from '../frontend/hooks/useApprovals';
import { useI18n } from '../lib/i18n';
import { tv, roleKeyLabel } from '../lib/i18n-util';
import { useMoney } from '../lib/money';
import { apiErrorMessage } from '../lib/api';
import { Modal, useConfirm, useToast } from '../components/ui/dialog';
import { TruncatedNotice } from '../components/TruncatedNotice';

export function ApprovalsPage() {
  const can = useCan();
  const { money, currency } = useMoney();
  const create = useCreateApproval();
  const { user } = useAuth();
  const [creating, setCreating] = useState(false);
  const { t: tr } = useI18n();
  const { data: approvals = [], isLoading, error } = useApprovals();
  const updateStatusMutation = useUpdateApprovalStatus();
  const confirm = useConfirm();
  const toast = useToast();
  const [viewing, setViewing] = useState<ApprovalData | null>(null);

  const handleStatusUpdate = async (approval: ApprovalData, status: 'Approved' | 'Rejected') => {
    if (!approval.id) return;
    const ok = await confirm({
      message: tr(status === 'Approved' ? 'ap2.approveConfirm' : 'ap2.rejectConfirm', { title: approval.title }),
      confirmLabel: tr(status === 'Approved' ? 'ap2.approve' : 'ap2.reject'),
      danger: status === 'Rejected',
    });
    if (!ok) return;
    updateStatusMutation.mutate({ id: approval.id, status }, {
      onSuccess: () => toast.success(tr(status === 'Approved' ? 'ap2.approvedOk' : 'ap2.rejectedOk')),
      onError: (e) => toast.error(apiErrorMessage(e)),
    });
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('ap2.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{tr('ap2.sub')}</p>
        </div>
        {can('approvals.write') && (
          <Button onClick={() => setCreating(true)} className="bg-sky-500/20 text-sky-300 border border-sky-500/30 hover:bg-sky-500/30 cursor-pointer">
            <Plus className="size-4 mr-2" />{tr('ap2.new')}
          </Button>
        )}
      </div>
      <TruncatedNotice path="/approvals" />

      {isLoading ? (
        <div className="flex h-80 items-center justify-center">
          <Loader2 className="size-8 animate-spin text-white/50" />
        </div>
      ) : error ? (
        <div className="p-12 text-center text-red-400">{tr('ap2.loadErr')}</div>
      ) : (
        <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-6">
          {approvals.map(approval => {
            const requester = approval.requester;
            return (
              <Card key={approval.id} className="glass-card border-white/10 hover:bg-white/[0.02] transition-colors relative overflow-hidden">
                <div className="p-6">
                  <div className="flex justify-between items-start mb-4">
                    <Badge className={`px-2 py-0.5 rounded text-[11px] uppercase tracking-wider font-semibold border ${
                      approval.status === 'Approved' ? 'bg-emerald-500/10 text-emerald-400 border-emerald-500/20' :
                      approval.status === 'Rejected' ? 'bg-red-500/10 text-red-400 border-red-500/20' :
                      approval.status === 'Pending' ? 'bg-amber-500/10 text-amber-400 border-amber-500/20' :
                      'bg-white/5 text-white/50 border-white/10'
                    }`}>
                      {tv(tr, 'as.', approval.status)}
                    </Badge>
                    <span className="text-xs text-white/40 font-mono">
                      {approval.createdAt ? new Date(approval.createdAt).toLocaleDateString() : ''}
                    </span>
                  </div>

                  <h3 className="text-lg font-semibold text-white mb-1 truncate">{approval.title}</h3>
                  <div className="flex items-center gap-2 mb-4 text-sm text-white/50">
                    <FileText className="size-4" />
                    <span>{approval.type}</span>
                    {approval.amount && (
                      <>
                        <span className="text-white/20">•</span>
                        <span className="text-white font-mono">{money(approval.amount, approval.currency)}</span>
                      </>
                    )}
                  </div>

                  <div className="flex items-center gap-3 p-3 rounded-lg bg-black/40 border border-white/5 mb-6">
                    <div aria-hidden="true" className="size-8 rounded-full bg-indigo-500/20 text-indigo-300 flex items-center justify-center text-xs font-medium border border-indigo-500/30">
                      {requester?.name?.charAt(0)?.toUpperCase() || '?'}
                    </div>
                    <div className="flex flex-col min-w-0">
                      <span className="text-sm font-medium text-white truncate">{requester?.name || tr('ap2.user')}</span>
                      {requester?.role && <span className="text-[11px] text-white/50 truncate">{roleKeyLabel(tr, requester.roleKey, requester.role)}</span>}
                    </div>
                  </div>

                  {approval.status === 'Pending' && can('approvals.decide') && approval.requesterId !== user?.id && (
                    <div className="flex gap-3">
                      <Button 
                        disabled={updateStatusMutation.isPending}
                        onClick={() => handleStatusUpdate(approval, 'Approved')}
                        className="flex-1 bg-emerald-500/20 text-emerald-300 border border-emerald-500/30 hover:bg-emerald-500/30 cursor-pointer disabled:opacity-50"
                      >
                        <CheckCircle className="size-4 mr-2" />
                        {tr('ap2.approve')}
                      </Button>
                      <Button 
                        variant="outline" 
                        disabled={updateStatusMutation.isPending}
                        onClick={() => handleStatusUpdate(approval, 'Rejected')}
                        className="flex-1 bg-red-500/10 text-red-400 border-red-500/20 hover:bg-red-500/20 hover:text-red-300 cursor-pointer disabled:opacity-50"
                      >
                        <XCircle className="size-4 mr-2" />
                        {tr('ap2.reject')}
                      </Button>
                    </div>
                  )}
                  {approval.status !== 'Pending' && (
                    <Button 
                      variant="outline" 
                      data-testid="approval-view"
                      onClick={() => setViewing(approval)}
                      className="w-full bg-transparent border-white/10 text-white/50 hover:text-white hover:bg-white/5 cursor-pointer"
                    >
                      {tr('ap2.view')}
                    </Button>
                  )}
                </div>
              </Card>
            );
          })}
          {approvals.length === 0 && (
            <div className="col-span-full p-12 text-center text-white/40 italic">
              {tr('ap2.empty')}
            </div>
          )}
        </div>
      )}

      {viewing && (
        <Modal title={viewing.title} onClose={() => setViewing(null)}>
          <dl className="p-5 grid grid-cols-[auto,1fr] gap-x-4 gap-y-3 text-sm" data-testid="approval-detail">
            <dt className="text-white/50">{tr('c.status')}</dt><dd className="text-white">{tv(tr, 'as.', viewing.status)}</dd>
            {viewing.type && <><dt className="text-white/50">{tr('ap2.f.type')}</dt><dd className="text-white">{viewing.type}</dd></>}
            {viewing.amount != null && <><dt className="text-white/50">{tr('sl.amount')}</dt><dd className="text-white font-mono">{money(viewing.amount, viewing.currency)}</dd></>}
            <dt className="text-white/50">{tr('ap2.requester')}</dt>
            <dd className="text-white">{viewing.requester?.name || '—'}{viewing.requester?.role ? ` · ${roleKeyLabel(tr, viewing.requester.roleKey, viewing.requester.role)}` : ''}{viewing.requester?.email && <span className="block text-xs text-white/50">{viewing.requester.email}</span>}</dd>
            <dt className="text-white/50">{tr('ap2.created')}</dt><dd className="text-white">{viewing.createdAt ? new Date(viewing.createdAt).toLocaleString() : '—'}</dd>
            {viewing.decidedAt && <><dt className="text-white/50">{tr('ap2.decided')}</dt><dd className="text-white">{new Date(viewing.decidedAt).toLocaleString()}{viewing.decidedByName ? ` · ${viewing.decidedByName}` : ''}</dd></>}
          </dl>
          <div className="px-5 pb-5 flex justify-end"><Button variant="ghost" onClick={() => setViewing(null)} className="text-white hover:bg-white/5">{tr('sl.close')}</Button></div>
        </Modal>
      )}

      {creating && (
        <FormModal
          title={tr('ap2.new')}
          initial={{ currency }}
          fields={[
            { name: 'title', label: tr('ap2.f.title'), required: true, maxLength: 300 },
            { name: 'type', label: tr('ap2.f.type'), maxLength: 50 },
            { name: 'amount', label: tr('sl.amount'), type: 'number', min: 0 },
            { name: 'currency', label: tr('org.currency'), type: 'currency' },
          ]}
          onSubmit={(v) => create.mutateAsync(toBody(v, ['amount']) as unknown as ApprovalData)}
          onClose={() => setCreating(false)}
        />
      )}
    </div>
  );
}
