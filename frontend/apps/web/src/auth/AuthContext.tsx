import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { api, ApiError } from '../api/client';
import type { UserProfile } from '../api/types';

interface AuthState {
  user: UserProfile | null;
  loading: boolean;
  refresh: () => Promise<UserProfile | null>;
  acceptLogin: (user: UserProfile) => void;
  logout: () => Promise<void>;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<UserProfile | null>(null);
  const [loading, setLoading] = useState(true);

  const refresh = useCallback(async () => {
    try {
      const profile = await api.get<UserProfile>('/api/auth/me');
      setUser(profile);
      return profile;
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) {
        setUser(null);
        return null;
      }
      throw error;
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void refresh().catch(() => setLoading(false));
  }, [refresh]);

  useEffect(() => {
    const onUnauthorized = () => { setUser(null); setLoading(false); };
    window.addEventListener('workhub:unauthorized', onUnauthorized);
    return () => window.removeEventListener('workhub:unauthorized', onUnauthorized);
  }, []);

  const acceptLogin = useCallback((profile: UserProfile) => setUser(profile), []);
  const logout = useCallback(async () => {
    await api.post<void>('/api/auth/logout', {});
    setUser(null);
  }, []);

  const value = useMemo(() => ({ user, loading, refresh, acceptLogin, logout }), [user, loading, refresh, acceptLogin, logout]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const value = useContext(AuthContext);
  if (!value) throw new Error('useAuth must be used inside AuthProvider.');
  return value;
}
