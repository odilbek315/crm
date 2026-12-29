import React from 'react';
import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { hasPendingJoin, rememberPendingJoin } from '../../../components/chat/pendingJoin';

export function ProtectedRoute() {
  const { isAuthenticated, isLoading } = useAuth();
  const location = useLocation();

  if (isLoading) {
    return (
      <div className="h-screen w-screen flex items-center justify-center bg-background">
        <div className="size-8 rounded-full border-t-2 border-emerald-500 animate-spin"></div>
      </div>
    );
  }

  if (!isAuthenticated) {
    // Guruhga taklif havolasi (/chat?join=…) kirishdan keyin ham ishlashi uchun token saqlanadi (faqat token, boshqa yo'naltirish yo'q)
    if (location.pathname === '/chat') rememberPendingJoin(location.search);
    return <Navigate to="/auth/login" replace />;
  }
  if (location.pathname !== '/chat' && hasPendingJoin()) return <Navigate to="/chat" replace />;

  return <Outlet />;
}

export function PermissionGuard({ requiredRole, children }: { requiredRole: string; children: React.ReactNode }) {
  const { user } = useAuth();
  
  if (!user || (user.role !== 'owner' && user.role !== 'admin' && user.role !== requiredRole)) {
    return null; // Don't render content if unauthorized
  }

  return <>{children}</>;
}
