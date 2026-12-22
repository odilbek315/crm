/// <reference types="vite/client" />

/** vite.config.ts dagi `i18n-split` plagini: har til uchun alohida lug'at bo'lagi. */
declare module 'virtual:i18n/*' {
  const dictionary: Record<string, string>;
  export default dictionary;
}
