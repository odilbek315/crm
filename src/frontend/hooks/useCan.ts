import { useAuth } from '../../lib/core/auth/AuthContext';
import { useMyAccess } from './useOrgAdmin';

/** Tugma va formalarni huquqqa qarab ko'rsatish uchun. Huquq yuklanguncha false; haqiqiy tekshiruv serverda. */
export function useCan() {
  const { activeOrgId } = useAuth();
  const { data } = useMyAccess(activeOrgId);
  return (permission: string) => !!data && permission in data.permissions;
}
