import { CheckCircle2, X } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useAuth } from '../auth/AuthContext';
import { RoleManagement } from '../components/RoleManagement';
import { Page } from './AlarmCenterPage';

export function RoleManagementPage() {
  const { refresh } = useAuth();
  const [notification, setNotification] = useState<{ tone: 'success' | 'error'; message: string }>();
  useEffect(() => {
    if (!notification) return;
    const timer = window.setTimeout(() => setNotification(undefined), 4200);
    return () => window.clearTimeout(timer);
  }, [notification]);

  return <Page title="角色管理" subtitle="配置页面、数据和业务按钮的细粒度访问权限">
    <RoleManagement onMessage={(tone, message) => setNotification({ tone, message })} onChanged={() => void refresh()}/>
    {notification && <div className={`toast ${notification.tone}`} role={notification.tone === 'error' ? 'alert' : 'status'}>{notification.tone === 'success' ? <CheckCircle2/> : <X/>}<span>{notification.message}</span><button aria-label="关闭提示" onClick={() => setNotification(undefined)}><X size={15}/></button></div>}
  </Page>;
}
