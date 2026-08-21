import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { authGateway, clearAccessToken, type AuthenticatedUser, type Permission } from '../services/authGateway';

interface AuthContextValue {
  user?: AuthenticatedUser;
  loading: boolean;
  login: (username: string, password: string) => Promise<void>;
  logout: () => void;
  refresh: () => Promise<void>;
  can: (permission: Permission) => boolean;
}

const AuthContext = createContext<AuthContextValue | undefined>(undefined);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [user, setUser] = useState<AuthenticatedUser>();
  const [loading, setLoading] = useState(true);
  const logout = useCallback(() => { clearAccessToken(); sessionStorage.removeItem('yolo-safe.access-token.user'); setUser(undefined); }, []);

  useEffect(() => {
    authGateway.current().then(setUser).finally(() => setLoading(false));
    const unauthorized = () => logout();
    window.addEventListener('yolo-safe:unauthorized', unauthorized);
    return () => window.removeEventListener('yolo-safe:unauthorized', unauthorized);
  }, [logout]);

  const value = useMemo<AuthContextValue>(() => ({
    user, loading,
    login: async (username, password) => setUser(await authGateway.login(username, password)),
    logout,
    refresh: async () => setUser(await authGateway.current()),
    can: permission => user?.permissions.includes(permission) ?? false
  }), [loading, logout, user]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const context = useContext(AuthContext);
  if (!context) throw new Error('useAuth must be used inside AuthProvider.');
  return context;
}
