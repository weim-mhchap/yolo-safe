import { apiBaseUrl, authorizedFetch, usingMockAuth, type UserRole } from './authGateway';

export interface UserAccount {
  id: string;
  username: string;
  displayName: string;
  role: UserRole;
  enabled: boolean;
  lastLoginAt?: string | null;
  createdAt: string;
}

export interface SaveUserAccount {
  username: string;
  displayName: string;
  role: UserRole;
  enabled: boolean;
  password?: string;
}
export type UpdateUserAccount = Pick<SaveUserAccount, 'username' | 'displayName' | 'role'>;

let mockUsers: UserAccount[] = [{ id: 'mock-admin', username: 'admin', displayName: '系统管理员', role: 'Administrator', enabled: true, lastLoginAt: new Date().toISOString(), createdAt: new Date().toISOString() }];

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await authorizedFetch(`${apiBaseUrl}${path}`, {
    ...init, headers: { 'Content-Type': 'application/json', ...init?.headers }
  });
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { detail?: string; title?: string } | null;
    throw new Error(problem?.detail ?? problem?.title ?? `用户接口请求失败：HTTP ${response.status}`);
  }
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}

export const userGateway = {
  list: () => usingMockAuth ? Promise.resolve([...mockUsers]) : request<UserAccount[]>('/api/users'),
  create: (user: SaveUserAccount) => {
    if (!usingMockAuth) return request<UserAccount>('/api/users', { method: 'POST', body: JSON.stringify(user) });
    const saved: UserAccount = { id: crypto.randomUUID(), username: user.username, displayName: user.displayName, role: user.role, enabled: user.enabled, createdAt: new Date().toISOString() };
    mockUsers = [...mockUsers, saved];
    return Promise.resolve(saved);
  },
  update: (id: string, user: UpdateUserAccount) => {
    if (!usingMockAuth) return request<UserAccount>(`/api/users/${id}`, { method: 'PUT', body: JSON.stringify(user) });
    const saved = { ...mockUsers.find(item => item.id === id)!, ...user };
    mockUsers = mockUsers.map(item => item.id === id ? saved : item);
    return Promise.resolve(saved);
  },
  setEnabled: (id: string, enabled: boolean) => {
    if (!usingMockAuth) return request<UserAccount>(`/api/users/${id}/enabled`, { method: 'PUT', body: JSON.stringify({ enabled }) });
    const saved = { ...mockUsers.find(item => item.id === id)!, enabled };
    mockUsers = mockUsers.map(item => item.id === id ? saved : item);
    return Promise.resolve(saved);
  },
  resetPassword: (id: string, password: string) => usingMockAuth
    ? Promise.resolve(mockUsers.find(item => item.id === id)!)
    : request<UserAccount>(`/api/users/${id}/password`, { method: 'PUT', body: JSON.stringify({ password }) }),
  delete: (id: string) => {
    if (!usingMockAuth) return request<void>(`/api/users/${id}`, { method: 'DELETE' });
    mockUsers = mockUsers.filter(item => item.id !== id);
    return Promise.resolve();
  }
};
