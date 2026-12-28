/**
 * To'liq emoji tanlagich (frimousse). Faqat `EmojiPopover` orqali dinamik yuklanadi — asosiy bo'lakka kirmaydi.
 * Ma'lumot o'z serverimizdan (`virtual:emojibase-url`, vite.config.ts → emojibase-self-host), CDN'ga so'rov yo'q.
 * Emojibase'da o'zbek tili yo'q: uz/uz-Cyrl uchun inglizcha ma'lumot + o'zbekcha nomlar va kalit so'zlar
 * (`emojiUz.ts`) + ruscha kalit so'zlar; ru → `ru`, en → `en`.
 */
import { useState } from 'react';
import { EmojiPicker, defaultEmojiDataResolver, type EmojiDataResolver } from 'frimousse';
import emojibaseUrl from 'virtual:emojibase-url';
import { useI18n } from '../../lib/i18n';
import { loadRecent, rememberEmoji } from './emojiRecent';
import { uzbekEmojiData } from './emojiUz';

export const emojiLocale = (language: string) => (language === 'en' ? 'en' : language === 'ru' ? 'ru' : language === 'uz-Cyrl' ? 'uz-Cyrl' : 'uz');

/** uz / uz-Cyrl — o'zimizning to'plam; qolganlari — Emojibase'ning o'zi. Ruscha kalit so'zlar yuklanmasa ham ishlaydi. */
const resolveEmojiData: EmojiDataResolver = async (locale, options) => {
  if (locale !== 'uz' && locale !== 'uz-Cyrl') return defaultEmojiDataResolver(locale, options);
  const [en, ru] = await Promise.all([
    defaultEmojiDataResolver('en', options),
    Promise.resolve(defaultEmojiDataResolver('ru', options)).catch(() => null),
  ]);
  return uzbekEmojiData(en, ru, locale === 'uz-Cyrl');
};

export default function EmojiPickerPanel({ onSelect }: { onSelect: (emoji: string) => void }) {
  const { t, language } = useI18n();
  const [recent, setRecent] = useState(loadRecent);
  const pick = (emoji: string) => { setRecent(rememberEmoji(emoji)); onSelect(emoji); };
  return (
    <EmojiPicker.Root locale={emojiLocale(language)} resolveEmojiData={resolveEmojiData} emojibaseUrl={emojibaseUrl} columns={8} onEmojiSelect={(e) => pick(e.emoji)}
      className="isolate flex h-[min(22rem,60vh)] w-full flex-col" data-testid="emoji-picker">
      <div className="p-2 pb-1">
        <EmojiPicker.Search placeholder={t('ch.emoji.search')} aria-label={t('ch.emoji.search')}
          // Telefonda klaviatura tanlagichni yopib qo'ymasin — faqat sichqonchali qurilmada darhol qidiruvga fokus
          autoFocus={typeof matchMedia === 'function' && matchMedia('(pointer: fine)').matches}
          className="w-full h-10 rounded-lg bg-white/5 border border-white/10 px-3 text-sm text-white placeholder:text-white/40 outline-none focus:border-sky-500/60" />
      </div>
      {recent.length > 0 && (
        <div className="px-2 pb-1" role="group" aria-label={t('ch.emoji.recent')}>
          <p className="px-1 pb-0.5 text-[11px] font-medium text-white/50">{t('ch.emoji.recent')}</p>
          <div className="flex flex-wrap">
            {recent.slice(0, 8).map((e) => (
              <button key={e} type="button" onClick={() => pick(e)} aria-label={e} className="size-10 inline-flex items-center justify-center rounded-md text-xl hover:bg-white/10">{e}</button>
            ))}
          </div>
        </div>
      )}
      <EmojiPicker.Viewport className="relative flex-1 outline-none">
        <EmojiPicker.Loading className="absolute inset-0 flex items-center justify-center text-sm text-white/50">{t('ch.emoji.loading')}</EmojiPicker.Loading>
        <EmojiPicker.Empty className="absolute inset-0 flex items-center justify-center text-sm text-white/50">{t('ch.emoji.empty')}</EmojiPicker.Empty>
        <EmojiPicker.List className="select-none pb-1.5"
          components={{
            CategoryHeader: ({ category, ...props }) => (
              <div className="bg-surface-raised px-3 pt-2.5 pb-1 text-[11px] font-medium text-white/50" {...props}>{category.label}</div>
            ),
            Row: ({ children, ...props }) => <div className="scroll-my-1.5 px-1.5" {...props}>{children}</div>,
            Emoji: ({ emoji, ...props }) => (
              <button className="flex size-10 items-center justify-center rounded-md text-xl data-[active]:bg-white/10" {...props}>{emoji.emoji}</button>
            ),
          }} />
      </EmojiPicker.Viewport>
      <div className="flex items-center gap-2 border-t border-white/10 px-2 py-1.5 min-h-11">
        <EmojiPicker.ActiveEmoji>
          {({ emoji }) => emoji
            ? <span className="flex-1 min-w-0 flex items-center gap-2 text-xs text-white/70"><span className="text-xl">{emoji.emoji}</span><span className="truncate">{emoji.label}</span></span>
            : <span className="flex-1 text-xs text-white/40">{t('ch.emoji.hint')}</span>}
        </EmojiPicker.ActiveEmoji>
        <EmojiPicker.SkinToneSelector aria-label={t('ch.emoji.skin')} title={t('ch.emoji.skin')} className="size-10 rounded-md text-xl hover:bg-white/10" />
      </div>
    </EmojiPicker.Root>
  );
}
