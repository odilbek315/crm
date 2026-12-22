import { useQuery } from '@tanstack/react-query';
import { api } from '../../lib/api';

export type RegistrationMode = 'open' | 'invite' | 'closed';
export interface AuthConfig {
  registration: RegistrationMode;
  /** null — CAPTCHA o'chiq (server kalitlari sozlanmagan) */
  captcha: { provider: 'turnstile'; siteKey: string; register: boolean; forgotPassword: boolean; webForms: boolean } | null;
}

/** Ommaviy autentifikatsiya sozlamalari: ro'yxatdan o'tish rejimi va CAPTCHA ochiq kaliti. */
export function useAuthConfig() {
  return useQuery<AuthConfig>({
    queryKey: ['auth-config'],
    queryFn: async () => (await api.get('/auth/config')).data,
    staleTime: 5 * 60_000,
  });
}
