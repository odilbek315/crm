import { useAuth } from '../../lib/core/auth/AuthContext';
import { useCan } from './useCan';
import { useMembers } from './useOrgAdmin';

/** Foydalanuvchi ID → ismi (a'zolar ro'yxatidan; huquq bo'lmasa so'ralmaydi va undefined qaytadi). */
export function usePersonName() {
  const { activeOrgId } = useAuth();
  const can = useCan();
  const { data: members = [] } = useMembers(activeOrgId, can('members.read'));
  return (id: string) => members.find((m) => m.userId === id)?.name;
}
