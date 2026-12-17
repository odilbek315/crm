import { useQuery } from '@tanstack/react-query';
import { api } from '../../lib/api';

export interface PlatformMe { admin: boolean; mfaRequired: boolean }

/** Joriy foydalanuvchi platforma adminimi (menyu va sahifa uchun; haqiqiy tekshiruv serverda). */
export const usePlatformMe = () =>
  useQuery<PlatformMe>({ queryKey: ['platform', 'me'], queryFn: async () => (await api.get('/platform/me')).data, staleTime: 60_000 });
