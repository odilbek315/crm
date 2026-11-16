import { Section, btnGhost } from './ui';
import { DEFAULT_PREFS, PRESETS, UiPrefs, useTheme } from '../../lib/theme';
import { languages, useI18n, type Language } from '../../lib/i18n';
import { Sun, Moon, Monitor } from 'lucide-react';

function Choice<T extends string>({ value, options, onChange }: { value: T; options: { id: T; label: string; icon?: React.ReactNode }[]; onChange: (v: T) => void }) {
  return (
    <div className="flex flex-wrap gap-2" role="radiogroup">
      {options.map((o) => (
        <button key={o.id} role="radio" aria-checked={value === o.id} onClick={() => onChange(o.id)}
          className={`px-3 py-1.5 rounded-lg text-sm border inline-flex items-center gap-2 transition-colors ${value === o.id ? 'bg-sky-500/20 text-sky-300 border-sky-500/40' : 'bg-white/5 text-white/70 border-white/10 hover:bg-white/10'}`}>
          {o.icon}{o.label}
        </button>
      ))}
    </div>
  );
}

const Row = ({ label, children }: { label: string; children: React.ReactNode }) => (
  <div className="grid sm:grid-cols-[180px_1fr] gap-2 items-start py-3 border-b border-white/5 last:border-0">
    <span className="text-sm text-white/60">{label}</span>{children}
  </div>
);

/** Ko'rinish sozlamalari: rejim, uslub (Liquid), rang, burchak, matn hajmi, til. Faqat shu qurilmada saqlanadi. */
export function AppearanceTab() {
  const { t, language, setLanguage } = useI18n();
  const { prefs, setPrefs } = useTheme();
  const size = (): { id: 'sm' | 'md' | 'lg'; label: string }[] => [{ id: 'sm', label: t('ap.sm') }, { id: 'md', label: t('ap.md') }, { id: 'lg', label: t('ap.lg') }];
  return (
    <Section title={t('ap.title')} hint={t('ap.hint')}>
      <Row label={t('ap.language')}>
        <Choice<Language> value={language} onChange={setLanguage} options={languages.map((l) => ({ id: l.code, label: l.label }))} />
      </Row>
      <Row label={t('ap.mode')}>
        <Choice<UiPrefs['mode']> value={prefs.mode} onChange={(mode) => setPrefs({ mode })} options={[
          { id: 'light', label: t('ap.mode.light'), icon: <Sun className="size-4" /> },
          { id: 'dark', label: t('ap.mode.dark'), icon: <Moon className="size-4" /> },
          { id: 'system', label: t('ap.mode.system'), icon: <Monitor className="size-4" /> },
        ]} />
      </Row>
      <Row label={t('ap.style')}>
        <Choice<UiPrefs['style']> value={prefs.style} onChange={(style) => setPrefs({ style })} options={[
          { id: 'solid', label: t('ap.style.solid') }, { id: 'liquid', label: t('ap.style.liquid') },
        ]} />
      </Row>
      <Row label={t('ap.preset')}>
        <div className="flex flex-wrap gap-3" role="radiogroup">
          {PRESETS.map((p) => (
            <button key={p.id} role="radio" aria-checked={prefs.preset === p.id} aria-label={t('ap.preset.' + p.id)} title={t('ap.preset.' + p.id)}
              onClick={() => setPrefs({ preset: p.id })}
              className={`size-8 rounded-full border-2 transition-transform ${prefs.preset === p.id ? 'border-white scale-110' : 'border-transparent hover:scale-105'}`}
              style={{ background: p.color }} />
          ))}
        </div>
      </Row>
      <Row label={t('ap.radius')}><Choice value={prefs.radius} onChange={(radius) => setPrefs({ radius })} options={size()} /></Row>
      <Row label={t('ap.scale')}><Choice value={prefs.scale} onChange={(scale) => setPrefs({ scale })} options={size()} /></Row>
      <div className="pt-2"><button className={btnGhost} onClick={() => setPrefs(DEFAULT_PREFS)}>{t('ap.reset')}</button></div>
    </Section>
  );
}
