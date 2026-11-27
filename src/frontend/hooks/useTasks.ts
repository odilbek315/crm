import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { api, listAll, pick } from '../../lib/api';

export interface TaskData {
  id?: string;
  title: string;
  description?: string | null;
  status?: string;
  priority?: string;
  dueDate?: string | null;
  assigneeUserId?: string | null;
}

export function useTasks() {
  return useQuery<TaskData[]>({
    queryKey: ['tasks'],
    queryFn: async () => {
      return listAll('/tasks');
    }
  });
}

export function useCreateTask() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (data: TaskData) => {
      const res = await api.post('/tasks', pick(data as any, ['title','description','status','priority','dueDate','assigneeUserId']));
      return res.data;
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['tasks'] });
    }
  });
}

export function useUpdateTask() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ id, data }: { id: string; data: Partial<TaskData> }) => {
      const res = await api.patch(`/tasks/${id}`, pick(data as any, ['title','description','status','priority','dueDate','assigneeUserId']));
      return res.data;
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['tasks'] });
    }
  });
}

export function useDeleteTask() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      await api.delete(`/tasks/${id}`);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['tasks'] });
    }
  });
}
