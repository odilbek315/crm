import React, { Suspense } from 'react';
import { lazyPage } from './lib/lazyPage';
import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import { MutationCache, QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AuthProvider } from './lib/core/auth/AuthContext';
import { TenantProvider } from './lib/core/tenant/TenantContext';
import { ProtectedRoute } from './lib/core/security/Guards';
import { I18nProvider } from './lib/i18n';
import { ThemeProvider } from './lib/theme';
import { AuthLayout } from './pages/auth/AuthLayout';
import { comingSoon } from './lib/comingSoon';
import { NotFound } from './components/PageNotice';
import { ConfirmProvider, ToastProvider } from './components/ui/dialog';

// Har saqlashdan keyin "kursi yo'q valyuta" ogohlantirishi yangilanadi
const queryClient: QueryClient = new QueryClient({
  // 4xx (ruxsat yo'q, topilmadi) qayta urinishdan o'zgarmaydi: xabar darrov ko'rinsin
  defaultOptions: { queries: { retry: (count, error) => {
    const status = (error as { response?: { status?: number } }).response?.status ?? 0;
    return !(status >= 400 && status < 500) && count < 3;
  } } },
  mutationCache: new MutationCache({ onSuccess: () => { void queryClient.invalidateQueries({ queryKey: ['currencies'] }); } }),
});

// Lazy load layout and pages for Performance (Code Splitting)
const DashboardLayout = lazyPage(() => import('./components/layout/DashboardLayout').then(res => ({ default: res.DashboardLayout })));
const DashboardPage = lazyPage(() => import('./pages/DashboardPage').then(res => ({ default: res.DashboardPage })));
const LeadsPage = lazyPage(() => import('./pages/LeadsPage').then(res => ({ default: res.LeadsPage })));
const LeadDetailPage = lazyPage(() => import('./pages/LeadDetailPage').then(res => ({ default: res.LeadDetailPage })));
const CustomersPage = lazyPage(() => import('./pages/CustomersPage').then(res => ({ default: res.CustomersPage })));
const CustomerDetailPage = lazyPage(() => import('./pages/CustomerDetailPage').then(res => ({ default: res.CustomerDetailPage })));
const WarehousePage = lazyPage(() => import('./pages/WarehousePage').then(res => ({ default: res.WarehousePage })));
const FinancePage = lazyPage(() => import('./pages/FinancePage').then(res => ({ default: res.FinancePage })));
const TasksPage = lazyPage(() => import('./pages/TasksPage').then(res => ({ default: res.TasksPage })));
const HRPage = lazyPage(() => import('./pages/HRPage').then(res => ({ default: res.HRPage })));
const DocumentsPage = lazyPage(() => import('./pages/DocumentsPage').then(res => ({ default: res.DocumentsPage })));
const ReportsPage = lazyPage(() => import('./pages/ReportsPage').then(res => ({ default: res.ReportsPage })));
const SalesPage = lazyPage(() => import('./pages/SalesPage').then(res => ({ default: res.SalesPage })));
const DealDetailPage = lazyPage(() => import('./pages/DealDetailPage').then(res => ({ default: res.DealDetailPage })));
const AuditLogPage = lazyPage(() => import('./pages/AuditLogPage').then(res => ({ default: res.AuditLogPage })));
const ChatPage = lazyPage(() => import('./pages/ChatPage').then(res => ({ default: res.ChatPage })));
const ApprovalsPage = lazyPage(() => import('./pages/ApprovalsPage').then(res => ({ default: res.ApprovalsPage })));
const ActivityPage = lazyPage(() => import('./pages/ActivityPage').then(res => ({ default: res.ActivityPage })));
const SettingsPage = lazyPage(() => import('./pages/SettingsPage').then(res => ({ default: res.SettingsPage })));
const ProfilePage = lazyPage(() => import('./pages/ProfilePage').then(res => ({ default: res.ProfilePage })));

const AnalyticsPage = lazyPage(() => import('./pages/AnalyticsPage').then(res => ({ default: res.AnalyticsPage })));
const MarketplacePage = lazyPage(() => import('./pages/MarketplacePage').then(res => ({ default: res.MarketplacePage })));
const CallsPage = lazyPage(() => import('./pages/CallsPage').then(res => ({ default: res.CallsPage })));
const PlatformPage = lazyPage(() => import('./pages/PlatformPage').then(res => ({ default: res.PlatformPage })));
const LeadSourcesPage = lazyPage(() => import('./pages/LeadSourcesPage').then(res => ({ default: res.LeadSourcesPage })));
const IntegrationsPage = lazyPage(() => import('./pages/IntegrationsPage').then(res => ({ default: res.IntegrationsPage })));
const DeveloperCenterPage = lazyPage(() => import('./pages/DeveloperCenterPage').then(res => ({ default: res.DeveloperCenterPage })));
const AiCenterPage = lazyPage(() => import('./pages/AiCenterPage').then(res => ({ default: res.AiCenterPage })));
const ComingSoonPage = lazyPage(() => import('./pages/ComingSoonPage').then(res => ({ default: res.ComingSoonPage })));

// Auth pages
const LoginPage = lazyPage(() => import('./pages/auth/LoginPage'));
const RegisterPage = lazyPage(() => import('./pages/auth/RegisterPage'));
const ForgotPasswordPage = lazyPage(() => import('./pages/auth/ForgotPasswordPage'));
const ResetPasswordPage = lazyPage(() => import('./pages/auth/ResetPasswordPage'));
const VerifyEmailPage = lazyPage(() => import('./pages/auth/VerifyEmailPage'));
const AcceptInvitePage = lazyPage(() => import('./pages/auth/AcceptInvitePage'));
const ConfirmEmailChangePage = lazyPage(() => import('./pages/auth/ConfirmEmailChangePage'));

// Fallback loader
const GlobalLoader = () => (
  <div className="h-screen w-screen flex items-center justify-center bg-background">
     <div className="size-8 rounded-full border-t-2 border-emerald-500 animate-spin"></div>
  </div>
);

export default function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <AuthProvider>
          <ThemeProvider>
          <I18nProvider>
            <ToastProvider>
            <ConfirmProvider>
            <TenantProvider>
            <Suspense fallback={<GlobalLoader />}>
            <Routes>
              {/* Public Auth Routes */}
              <Route path="/auth" element={<AuthLayout />}>
                <Route index element={<Navigate to="/auth/login" replace />} />
                <Route path="login" element={<LoginPage />} />
                <Route path="register" element={<RegisterPage />} />
                <Route path="forgot-password" element={<ForgotPasswordPage />} />
                <Route path="reset-password" element={<ResetPasswordPage />} />
                <Route path="verify-email" element={<VerifyEmailPage />} />
                <Route path="accept-invite" element={<AcceptInvitePage />} />
                <Route path="confirm-email" element={<ConfirmEmailChangePage />} />
              </Route>

              <Route path="/login" element={<Navigate to="/auth/login" replace />} />
              <Route path="/register" element={<Navigate to="/auth/register" replace />} />

              {/* Protected App Routes */}
              <Route element={<ProtectedRoute />}>
                <Route path="/" element={<DashboardLayout />}>
                  <Route index element={<DashboardPage />} />
                  <Route path="analytics" element={<AnalyticsPage />} />
                  {comingSoon.map((p) => <Route key={p.path} path={p.path} element={<ComingSoonPage titleKey={p.labelKey} />} />)}
                  <Route path="leads" element={<LeadsPage />} />
                  <Route path="leads/:id" element={<LeadDetailPage />} />
                  <Route path="lead-sources" element={<LeadSourcesPage />} />
                  <Route path="calls" element={<CallsPage />} />
                  <Route path="platform" element={<PlatformPage />} />
                  <Route path="customers" element={<CustomersPage />} />
                  <Route path="customers/:id" element={<CustomerDetailPage />} />
                  <Route path="sales" element={<SalesPage />} />
                  <Route path="deals/:id" element={<DealDetailPage />} />
                  <Route path="tasks" element={<TasksPage />} />
                  <Route path="hr" element={<HRPage />} />
                  <Route path="warehouse" element={<WarehousePage />} />
                  <Route path="finance" element={<FinancePage />} />
                  <Route path="documents" element={<DocumentsPage />} />
                  <Route path="reports" element={<ReportsPage />} />
                  <Route path="settings" element={<SettingsPage />} />
                  <Route path="profile" element={<ProfilePage />} />
                  <Route path="audit" element={<AuditLogPage />} />
                  <Route path="approvals" element={<ApprovalsPage />} />
                  <Route path="chat" element={<ChatPage />} />
                  <Route path="activity" element={<ActivityPage />} />
                  <Route path="ai" element={<AiCenterPage />} />
                  <Route path="marketplace" element={<MarketplacePage />} />
                  <Route path="integrations" element={<IntegrationsPage />} />
                  <Route path="developer" element={<DeveloperCenterPage />} />
                  <Route path="*" element={<NotFound />} />
                </Route>
              </Route>
            </Routes>
          </Suspense>
            </TenantProvider>
            </ConfirmProvider>
            </ToastProvider>
          </I18nProvider>
          </ThemeProvider>
      </AuthProvider>
    </BrowserRouter>
    </QueryClientProvider>
  );
}
