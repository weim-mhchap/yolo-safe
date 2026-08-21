import { KeyRound, LoaderCircle, Pencil, Plus, Power, Search, Shield, Trash2, UserCog, X } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { useAuth } from '../auth/AuthContext';
import { userGateway, type SaveUserAccount, type UpdateUserAccount, type UserAccount } from '../services/userGateway';
import { roleGateway, type RoleDefinition } from '../services/roleGateway';

const emptyUser: SaveUserAccount = { username: '', displayName: '', role: 'Viewer', enabled: true, password: '' };

export function UserManagement({ onMessage }: { onMessage: (tone: 'success' | 'error', message: string) => void }) {
  const { user: current, can } = useAuth();
  const [users, setUsers] = useState<UserAccount[]>([]);
  const [roles, setRoles] = useState<RoleDefinition[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [query, setQuery] = useState('');
  const [roleFilter, setRoleFilter] = useState('all');
  const [statusFilter, setStatusFilter] = useState('all');
  const [editing, setEditing] = useState<{ id?: string; value: SaveUserAccount }>();
  const [resetting, setResetting] = useState<{ user: UserAccount; password: string }>();
  const [deleting, setDeleting] = useState<UserAccount>();

  const load = () => { setLoading(true); Promise.all([userGateway.list(), roleGateway.list()]).then(([nextUsers,nextRoles])=>{setUsers(nextUsers);setRoles(nextRoles);}).catch(reason => onMessage('error', reason instanceof Error ? reason.message : '用户加载失败。')).finally(() => setLoading(false)); };
  useEffect(load, []);

  const filtered = useMemo(() => users.filter(user => {
    const keyword = query.trim().toLocaleLowerCase();
    const matchesQuery = !keyword || user.username.toLocaleLowerCase().includes(keyword) || user.displayName.toLocaleLowerCase().includes(keyword);
    const matchesRole = roleFilter === 'all' || user.role === roleFilter;
    const matchesStatus = statusFilter === 'all' || (statusFilter === 'enabled' ? user.enabled : !user.enabled);
    return matchesQuery && matchesRole && matchesStatus;
  }), [query, roleFilter, statusFilter, users]);

  const save = async () => {
    if (!editing || saving) return;
    setSaving(true);
    try {
      if (editing.id) {
        const value: UpdateUserAccount = { username: editing.value.username, displayName: editing.value.displayName, role: editing.value.role };
        await userGateway.update(editing.id, value);
      } else await userGateway.create(editing.value);
      setEditing(undefined); load(); onMessage('success', editing.id ? '用户资料已保存。' : '用户已创建。');
    } catch (reason) { onMessage('error', reason instanceof Error ? reason.message : '用户保存失败。'); }
    finally { setSaving(false); }
  };

  const toggleEnabled = async (user: UserAccount) => {
    try { await userGateway.setEnabled(user.id, !user.enabled); load(); onMessage('success', `${user.displayName} 已${user.enabled ? '停用' : '启用'}。`); }
    catch (reason) { onMessage('error', reason instanceof Error ? reason.message : '账号状态修改失败。'); }
  };

  const resetPassword = async () => {
    if (!resetting || saving) return;
    setSaving(true);
    try { await userGateway.resetPassword(resetting.user.id, resetting.password); setResetting(undefined); onMessage('success', '登录密码已重置。'); }
    catch (reason) { onMessage('error', reason instanceof Error ? reason.message : '密码重置失败。'); }
    finally { setSaving(false); }
  };

  const remove = async () => {
    if (!deleting) return;
    try { await userGateway.delete(deleting.id); setDeleting(undefined); load(); onMessage('success', '用户已删除。'); }
    catch (reason) { onMessage('error', reason instanceof Error ? reason.message : '用户删除失败。'); }
  };

  return <section className="panel user-config"><div className="panel-title"><div><h2><UserCog size={19}/> 用户列表</h2><p>共 {users.length} 个账号，当前显示 {filtered.length} 个</p></div>{can('user.create')&&<button className="primary-button" onClick={() => setEditing({ value: { ...emptyUser } })}><Plus size={16}/>添加用户</button>}</div>
    <div className="user-toolbar"><label className="user-search"><Search/><input aria-label="搜索用户" placeholder="搜索用户名或姓名" value={query} onChange={event=>setQuery(event.target.value)}/></label><select aria-label="按角色筛选" value={roleFilter} onChange={event=>setRoleFilter(event.target.value)}><option value="all">全部角色</option>{roles.map(role=><option key={role.key} value={role.key}>{role.name}</option>)}</select><select aria-label="按状态筛选" value={statusFilter} onChange={event=>setStatusFilter(event.target.value)}><option value="all">全部状态</option><option value="enabled">已启用</option><option value="disabled">已停用</option></select><button className="secondary-button" onClick={()=>{setQuery('');setRoleFilter('all');setStatusFilter('all');}}>重置</button></div>
    <div className="user-table table-wrap" aria-busy={loading}><table><thead><tr><th>用户</th><th>角色</th><th>状态</th><th>最近登录</th><th>操作</th></tr></thead><tbody>{loading ? <tr><td colSpan={5}><span className="loading-caption"><LoaderCircle className="spin"/>正在加载用户</span></td></tr> : filtered.length===0 ? <tr><td colSpan={5} className="table-empty">没有符合条件的用户</td></tr> : filtered.map(user => <tr key={user.id}><td><strong>{user.displayName}</strong><small>{user.username}</small></td><td><span className={`role-badge ${user.role.toLowerCase()}`}><Shield size={13}/>{roles.find(role=>role.key===user.role)?.name??user.role}</span></td><td>{user.enabled ? <span className="status-badge confirmed">已启用</span> : <span className="status-badge false-positive">已停用</span>}</td><td>{user.lastLoginAt ? new Date(user.lastLoginAt).toLocaleString('zh-CN', { hour12: false }) : '从未登录'}</td><td className="action-cell">{can('user.edit')&&<button className="text-button" onClick={() => setEditing({ id: user.id, value: { username: user.username, displayName: user.displayName, role: user.role, enabled: user.enabled } })}><Pencil size={14}/>编辑</button>}{can('user.enable')&&user.id!==current?.id&&<button className="text-button" onClick={()=>void toggleEnabled(user)}><Power size={14}/>{user.enabled?'停用':'启用'}</button>}{can('user.password.reset')&&<button className="text-button" onClick={()=>setResetting({user,password:''})}><KeyRound size={14}/>重置密码</button>}{can('user.delete')&&user.id !== current?.id && <button className="text-button danger-text" onClick={() => setDeleting(user)}><Trash2 size={14}/>删除</button>}</td></tr>)}</tbody></table></div>
    {editing && <div className="modal-backdrop"><section className="config-modal user-modal" role="dialog" aria-modal="true" aria-labelledby="user-dialog-title"><header><div><span>IDENTITY MANAGEMENT</span><h2 id="user-dialog-title">{editing.id ? '编辑用户资料' : '添加用户'}</h2><p>账号状态和密码使用独立权限操作</p></div><button className="icon-button" aria-label="关闭用户编辑" onClick={() => setEditing(undefined)}><X/></button></header><div className="modal-form">
      <label><span className="field-label">用户名<strong>*</strong></span><input autoFocus value={editing.value.username} onChange={event => setEditing({ ...editing, value: { ...editing.value, username: event.target.value } })}/></label>
      <label><span className="field-label">显示名称<strong>*</strong></span><input value={editing.value.displayName} onChange={event => setEditing({ ...editing, value: { ...editing.value, displayName: event.target.value } })}/></label>
      <label className="full-field"><span className="field-label">所属角色</span><select value={editing.value.role} onChange={event => setEditing({ ...editing, value: { ...editing.value, role: event.target.value } })}>{roles.map(role=><option key={role.key} value={role.key}>{role.name}</option>)}</select><small>{roles.find(role=>role.key===editing.value.role)?.description??'请选择角色'}</small></label>
      {!editing.id&&<><label><span className="field-label">初始密码<strong>*</strong></span><input type="password" autoComplete="new-password" value={editing.value.password ?? ''} onChange={event => setEditing({ ...editing, value: { ...editing.value, password: event.target.value } })}/><small>至少10位，包含大小写字母和数字</small></label><label><span className="field-label">初始状态</span><select value={editing.value.enabled?'enabled':'disabled'} onChange={event=>setEditing({...editing,value:{...editing.value,enabled:event.target.value==='enabled'}})}><option value="enabled">创建后启用</option><option value="disabled">创建后停用</option></select></label></>}
    </div><footer><button className="secondary-button" onClick={() => setEditing(undefined)}>取消</button><button className="primary-button" disabled={saving} onClick={() => void save()}>{saving && <LoaderCircle className="spin"/>}保存用户</button></footer></section></div>}
    {resetting&&<div className="modal-backdrop"><section className="config-modal password-modal" role="dialog" aria-modal="true"><header><div><span>CREDENTIAL RESET</span><h2>重置 {resetting.user.displayName} 的密码</h2><p>保存后旧密码立即失效</p></div><button className="icon-button" aria-label="关闭密码重置" onClick={()=>setResetting(undefined)}><X/></button></header><div className="modal-form"><label className="full-field"><span className="field-label">新密码<strong>*</strong></span><input autoFocus type="password" autoComplete="new-password" value={resetting.password} onChange={event=>setResetting({...resetting,password:event.target.value})}/><small>至少10位，包含大小写字母和数字</small></label></div><footer><button className="secondary-button" onClick={()=>setResetting(undefined)}>取消</button><button className="primary-button" disabled={saving||!resetting.password} onClick={()=>void resetPassword()}>{saving&&<LoaderCircle className="spin"/>}确认重置</button></footer></section></div>}
    {deleting && <div className="zone-confirm-backdrop"><section className="zone-confirm-dialog" role="alertdialog" aria-modal="true"><div className="zone-confirm-icon"><Trash2/></div><div><span>DELETE USER</span><h3>删除用户？</h3><p>确定删除“{deleting.displayName}”吗？该账号将立即失去访问权限。</p></div><footer><button className="secondary-button" onClick={() => setDeleting(undefined)}>取消</button><button className="danger-button" onClick={() => void remove()}><Trash2/>确认删除</button></footer></section></div>}
  </section>;
}
