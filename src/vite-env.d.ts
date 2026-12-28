/// <reference types="vite/client" />

/** vite.config.ts dagi `i18n-split` plagini: har til uchun alohida lug'at bo'lagi. */
declare module 'virtual:i18n/*' {
  const dictionary: Record<string, string>;
  export default dictionary;
}

/** vite.config.ts dagi `emojibase-self-host` plagini: o'z serverimizdagi Emojibase ma'lumotlari manzili (CDN emas). */
declare module 'virtual:emojibase-url' {
  const url: string;
  export default url;
}
