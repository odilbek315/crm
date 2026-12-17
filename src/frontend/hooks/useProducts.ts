import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { api, listAll, pick } from '../../lib/api';

export interface ProductData {
  id?: string;
  name: string;
  sku: string;
  category: string;
  price: number;
  cost: number;
  currency?: string;
  stock: number;
  /** goods — tovar (qoldiq yuritiladi), service — xizmat (qoldiqsiz) */
  kind?: 'goods' | 'service';
  brand?: string | null;
  mxikCode?: string | null;
  packageCode?: string | null;
  unitName?: string | null;
  status?: string;
}

export function useProducts() {
  return useQuery<ProductData[]>({
    queryKey: ['products'],
    queryFn: async () => {
      return listAll('/products');
    }
  });
}

export function useCreateProduct() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (data: ProductData) => {
      const res = await api.post('/products', pick(data as any, ['name','sku','category','price','cost','currency','stock','kind','status','brand','mxikCode','packageCode','unitName']));
      return res.data;
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['products'] });
    }
  });
}

export function useUpdateProduct() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ id, data }: { id: string; data: Partial<ProductData> }) => {
      const res = await api.patch(`/products/${id}`, pick(data as any, ['name','sku','category','price','cost','currency','stock','kind','status','brand','mxikCode','packageCode','unitName']));
      return res.data;
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['products'] });
    }
  });
}

export function useDeleteProduct() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      await api.delete(`/products/${id}`);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['products'] });
    }
  });
}
