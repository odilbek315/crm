import { useAuth } from '../../lib/core/auth/AuthContext';
import { useCan } from './useCan';
import { MemberView, useMembers } from './useOrgAdmin';

/** Foydalanuvchi ID → ismi (a'zolar ro'yxatidan; huquq bo'lmasa so'ralmaydi va undefined qaytadi). */
export function usePersonName() {
  const { activeOrgId } = useAuth();
  const can = useCan();
  const { data: members = [] } = useMembers(activeOrgId, can('members.read'));
  return (id: string) => members.find((m) => m.userId === id)?.name;
}

/** Foydalanuvchi ID → a'zo yozuvi (rasm versiyasi, lavozim, telefon...). Huquq bo'lmasa — undefined. */
export function usePeople() {
  const { activeOrgId } = useAuth();
  const can = useCan();
  const { data: members = [], isLoading } = useMembers(activeOrgId, can('members.read'));
  const find = (id: string | null | undefined): MemberView | undefined => (id ? members.find((m) => m.userId === id) : undefined);
  /** Ro'yxat hali yuklanmoqda ("topilmadi" deb ko'rsatmaslik uchun) */
  find.loading = isLoading;
  return find;
}
