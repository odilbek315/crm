import React, { useEffect, useState } from 'react';
import { useI18n } from '../../lib/i18n';
import { OrgSettings, SmsPlaceholderMode } from '../../frontend/hooks/useOrgAdmin';
import { inputClass, selectClass } from './ui';

/** Avtomatika SMS'i: kunlik chegaralar va ommaviy lid matnini qo'yish qoidasi (SMS-spam himoyasi). Bo'sh — server standarti. */
export function SmsSetting({ settings, disabled, onChange }: { settings: OrgSettings; disabled: boolean; onChange: (b: object) => void }) {
  const { t } = useI18n();
  const [daily, setDaily] = useState(settings.smsDailyLimit?.toString() ?? '');
  const [perNumber, setPerNumber] = useState(settings.smsDailyLimitPerNumber?.toString() ?? '');
  useEffect(() => { setDaily(settings.smsDailyLimit?.toString() ?? ''); setPerNumber(settings.smsDailyLimitPerNumber?.toString() ?? ''); }, [settings.smsDailyLimit, settings.smsDailyLimitPerNumber]);
  const save = (field: 'smsDailyLimit' | 'smsDailyLimitPerNumber', raw: string, current: number | null | undefined) => {
    const n = Number.parseInt(raw, 10);
    if (raw.trim() === '' || Number.isNaN(n) || n === current) return;
    onChange({ [field]: n });
  };
  return (
    <div className="space-y-2 py-3" data-testid="sms-setting">
      <p className="text-sm text-white">{t('sms.title')}</p>
      <p className="text-xs text-white/50">{t('sms.hint')}</p>
      <div className="flex flex-wrap items-center gap-3 text-xs text-white/70">
        <label className="flex items-center gap-2">{t('sms.daily')}
          <input className={`${inputClass} w-24`} type="number" min={0} max={100000} disabled={disabled} placeholder={t('sms.default')}
            value={daily} onChange={(e) => setDaily(e.target.value)} onBlur={() => save('smsDailyLimit', daily, settings.smsDailyLimit)} />
        </label>
        <label className="flex items-center gap-2">{t('sms.perNumber')}
          <input className={`${inputClass} w-20`} type="number" min={0} max={1000} disabled={disabled} placeholder={t('sms.default')}
            value={perNumber} onChange={(e) => setPerNumber(e.target.value)} onBlur={() => save('smsDailyLimitPerNumber', perNumber, settings.smsDailyLimitPerNumber)} />
        </label>
        <label className="flex items-center gap-2">{t('sms.public')}
          <select className={selectClass} disabled={disabled} value={settings.smsPublicPlaceholders ?? 'strip'}
            onChange={(e) => onChange({ smsPublicPlaceholders: e.target.value as SmsPlaceholderMode })}>
            <option value="strip">{t('sms.public.strip')}</option>
            <option value="sanitize">{t('sms.public.sanitize')}</option>
            <option value="allow">{t('sms.public.allow')}</option>
          </select>
        </label>
      </div>
    </div>
  );
}
