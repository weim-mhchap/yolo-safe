import { useCallback, useEffect, useState } from 'react';
import { LoadingScreen } from './components/LoadingScreen';
import { ManagementShell } from './components/ManagementShell';
import { useMonitoring } from './hooks/useMonitoring';
import { AlarmCenterPage } from './pages/AlarmCenterPage';
import { HistoryPage } from './pages/HistoryPage';
import { SettingsPage } from './pages/SettingsPage';
import { WallboardPage } from './pages/WallboardPage';
import { LoginPage } from './pages/LoginPage';
import { useAuth } from './auth/AuthContext';
import { pageFromPath, pathForPage, permissionForPage, resolveAccessiblePage, type Page } from './accessControl';
import { UserManagementPage } from './pages/UserManagementPage';
import { RoleManagementPage } from './pages/RoleManagementPage';

export type { Page } from './accessControl';

export default function App() {
  const { user, loading } = useAuth();
  if (loading) return <LoadingScreen page="wallboard"/>;
  if (!user) return <LoginPage/>;
  return <AuthenticatedApp/>;
}

function AuthenticatedApp() {
  const [page, setPage] = useState<Page>(() => pageFromPath(window.location.pathname));
  const { can, user } = useAuth();
  const { snapshot, error } = useMonitoring();

  useEffect(() => {
    const handlePopState = () => setPage(pageFromPath(window.location.pathname));
    window.addEventListener('popstate', handlePopState);
    return () => window.removeEventListener('popstate', handlePopState);
  }, []);

  const navigate = useCallback((nextPage: Page) => {
    if (!can(permissionForPage(nextPage))) nextPage = resolveAccessiblePage(nextPage, user?.permissions ?? []);
    const nextPath = pathForPage(nextPage);
    if (window.location.pathname !== nextPath) window.history.pushState({}, '', nextPath);
    setPage(nextPage);
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }, [can, user?.permissions]);

  useEffect(() => {
    if (!can(permissionForPage(page))) navigate(page);
  }, [can, navigate, page]);

  if (error) return <main className="fatal-state"><strong>无法加载安全态势</strong><span>{error}</span><button onClick={() => location.reload()}>重新加载</button></main>;
  if (!snapshot) return <LoadingScreen page={page}/>;
  if (page === 'wallboard') return <WallboardPage snapshot={snapshot} onOpenManagement={() => navigate('alarms')}/>;
  return <ManagementShell page={page} onNavigate={navigate}>
    {page === 'alarms' && <AlarmCenterPage alarms={snapshot.alarms}/>}
    {page === 'history' && <HistoryPage cameras={snapshot.cameras}/>}
    {page === 'settings' && <SettingsPage cameras={snapshot.cameras}/>}
    {page === 'users' && <UserManagementPage/>}
    {page === 'roles' && <RoleManagementPage/>}
  </ManagementShell>;
}
