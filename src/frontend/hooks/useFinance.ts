import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { api, listAll } from '../../lib/api';
import type { VatMode } from './useOrgAdmin';

function mapInvoice(i: any): InvoiceData {
  return {
    id: i.id, amount: Number(i.amount), currency: i.currency, vatMode: i.vatMode, vatRate: Number(i.vatRate), vatAmount: Number(i.vatAmount), dueDate: i.dueDate, status: i.status, customerId: i.customerId,
    customer: i.customerId ? { id: i.customerId, name: i.customerName ?? '', email: '', company: null } : undefined,
    organizationId: '', createdAt: i.createdAt,
  };
}

export interface ProductData {
  id: string;
  name: string;
  sku: string;
  category: string;
  price: number;
  cost: number;
  currency: string;
  stock: number;
  kind?: 'goods' | 'service';
  status: string;
  brand?: string | null;
}

export interface InvoiceItemData {
  id: string;
  quantity: number;
  price: number;
  invoiceId: string;
  productId: string;
  product?: ProductData;
}

export interface InvoiceData {
  id: string;
  amount: number;
  currency: string;
  vatMode: VatMode;
  vatRate: number;
  vatAmount: number;
  dueDate: string;
  status: string;
  customerId: string;
  customer?: {
    id: string;
    name: string;
    email: string;
    company?: string | null;
  };
  organizationId: string;
  items?: InvoiceItemData[];
  createdAt: string;
}

export interface PaginatedInvoicesResponse {
  data: InvoiceData[];
  meta: {
    totalItems: number;
    totalPages: number;
    page: number;
    limit: number;
  };
}

export interface FinanceStatsResponse {
  totalRevenue: number;
  outstandingReceivables: number;
  paidCount: number;
  unpaidCount: number;
  overdueCount: number;
  totalInvoicesCount: number;
  paidRatio: number;
  inventoryValuation: number;
  cashFlow: { month: string; income: number; expense: number }[];
}

export interface CreateInvoicePayload {
  customerId: string;
  dueDate: string;
  currency?: string;
  vatMode?: VatMode;
  items: {
    productId: string;
    quantity: number;
  }[];
}

// Hook to fetch financial stats (Total Revenue, Outstanding Receivables, etc.)
export function useFinanceStats() {
  return useQuery<FinanceStatsResponse>({
    queryKey: ['finance', 'stats'],
    queryFn: async () => {
      const res = await api.get('/analytics/finance');
      return res.data;
    },
    staleTime: 5000, // Refresh every 5 seconds or keep fresh
  });
}

// Alias to match implementation plan naming
export const useFinancialMetrics = useFinanceStats;

// Hook to fetch paginated invoices
export function useInvoices(page: number, limit = 10) {
  return useQuery<PaginatedInvoicesResponse>({
    queryKey: ['invoices', page, limit],
    queryFn: async () => {
      const res = await api.get('/invoices', { params: { page, limit } });
      return { data: res.data.items.map(mapInvoice), meta: res.data.meta };
    },
    staleTime: 5000,
  });
}

// Hook to fetch products for invoice line items selection
export function useProducts() {
  return useQuery<ProductData[]>({
    queryKey: ['products'],
    queryFn: async () => {
      return listAll<ProductData>('/products');
    },
    staleTime: 10000,
  });
}

// Hook to create a new invoice (Safe transaction calculations strictly on backend)
export function useCreateInvoice() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (payload: CreateInvoicePayload) => {
      const res = await api.post('/invoices', payload);
      return res.data;
    },
    onSuccess: () => {
      // Invalidate query caches to trigger UI refresh
      queryClient.invalidateQueries({ queryKey: ['finance'] });
      queryClient.invalidateQueries({ queryKey: ['invoices'] });
      queryClient.invalidateQueries({ queryKey: ['products'] }); // Refetches stock levels
    }
  });
}

// Hook to mark an invoice as Paid (Triggers Workflow Engine trigger inside backend)
export function usePayInvoice() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      await api.post(`/invoices/${id}/pay`);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['finance'] });
      queryClient.invalidateQueries({ queryKey: ['invoices'] });
    }
  });
}

/** Hisob-fakturani bekor qilish (to'lanmaganini): ombordan chiqqan tovar qoldiqqa qaytadi (serverda). */
export function useCancelInvoice() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => { await api.post(`/invoices/${id}/cancel`); },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['finance'] });
      queryClient.invalidateQueries({ queryKey: ['invoices'] });
      queryClient.invalidateQueries({ queryKey: ['products'] });
      queryClient.invalidateQueries({ queryKey: ['analytics'] });
    },
  });
}
