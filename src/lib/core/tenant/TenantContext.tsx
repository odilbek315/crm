import React, { createContext, useContext } from 'react';
import { useAuth } from '../auth/AuthContext';

interface Organization {
  id: string;
  name: string;
}

interface TenantContextType {
  currentTenant: Organization | null;
  setCurrentTenant: (tenant: Organization) => Promise<void>;
  availableTenants: Organization[];
  isLoading: boolean;
}

const TenantContext = createContext<TenantContextType | undefined>(undefined);

/** Korxonalar ro'yxati va faol korxona AuthContext (/auth/me) dan olinadi; o'tish serverda a'zolik tekshiruvi bilan. */
export function TenantProvider({ children }: { children: React.ReactNode }) {
  const { organizations, activeOrgId, switchOrg, isLoading } = useAuth();
  const currentTenant = organizations.find((o) => o.id === activeOrgId) ?? null;

  const setCurrentTenant = async (tenant: Organization) => {
    await switchOrg(tenant.id);
  };

  return (
    <TenantContext.Provider value={{ currentTenant, setCurrentTenant, availableTenants: organizations, isLoading }}>
      {children}
    </TenantContext.Provider>
  );
}

export const useTenant = () => {
  const context = useContext(TenantContext);
  if (context === undefined) throw new Error('useTenant must be used within a TenantProvider');
  return context;
};
