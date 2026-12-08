import { useEffect } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  ApiError,
  fetchSession,
  lockSession,
  subscribeToSessionLocked,
  unlockSession,
  type SessionState,
} from "@/api/client";

export const SESSION_QUERY_KEY = ["session"] as const;

export function useSessionQuery() {
  const queryClient = useQueryClient();

  useEffect(() => {
    return subscribeToSessionLocked(() => {
      queryClient.setQueryData<SessionState>(SESSION_QUERY_KEY, (prev) => ({
        unlocked: false,
        idleExpiresAt: null,
        lockedOutUntil: prev?.lockedOutUntil ?? null,
      }));
      queryClient.removeQueries({
        predicate: (query) => query.queryKey[0] !== SESSION_QUERY_KEY[0],
      });
      void queryClient.invalidateQueries({ queryKey: SESSION_QUERY_KEY });
    });
  }, [queryClient]);

  return useQuery({
    queryKey: SESSION_QUERY_KEY,
    queryFn: fetchSession,
    retry: false,
    staleTime: 30_000,
  });
}

export function useUnlockMutation() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: (passphrase: string) => unlockSession(passphrase),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: SESSION_QUERY_KEY });
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.code === "too_many_attempts") {
        await queryClient.invalidateQueries({ queryKey: SESSION_QUERY_KEY });
      }
    },
  });
}

export function useLockMutation() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: lockSession,
    onSuccess: async () => {
      queryClient.setQueryData<SessionState>(SESSION_QUERY_KEY, {
        unlocked: false,
        idleExpiresAt: null,
        lockedOutUntil: null,
      });
      queryClient.removeQueries({
        predicate: (query) => query.queryKey[0] !== SESSION_QUERY_KEY[0],
      });
      await queryClient.invalidateQueries({ queryKey: SESSION_QUERY_KEY });
    },
  });
}
