import { Check, KeyRound, LoaderCircle, Plus, Save, ShieldCheck, Trash2 } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { setGroupPermissions, togglePermission } from '../accessControl';
import { useAuth } from '../auth/AuthContext';
import { roleGateway, type PermissionDefinition, type RoleDefinition, type SaveRole } from '../services/roleGateway';
import type { Permission } from '../services/authGateway';

interface RoleDraft extends SaveRole { key?: string; isSystem: boolean; }

export function RoleManagement({ onMessage, onChanged }: { onMessage: (tone:'success'|'error', message:string)=>void; onChanged?:()=>void }) {
  const { can } = useAuth();
  const [roles,setRoles]=useState<RoleDefinition[]>([]);
  const [catalog,setCatalog]=useState<PermissionDefinition[]>([]);
  const [loading,setLoading]=useState(true);
  const [saving,setSaving]=useState(false);
  const [draft,setDraft]=useState<RoleDraft>();
  const [deleting,setDeleting]=useState<RoleDefinition>();
  const groups=useMemo(()=>Array.from(new Set(catalog.map(item=>item.group))),[catalog]);

  const selectRole=(role:RoleDefinition)=>setDraft({key:role.key,name:role.name,description:role.description,permissions:[...role.permissions],isSystem:role.isSystem});
  const load=(preferredKey?:string)=>{setLoading(true);Promise.all([roleGateway.list(),roleGateway.permissions()]).then(([nextRoles,nextCatalog])=>{setRoles(nextRoles);setCatalog(nextCatalog);const selected=nextRoles.find(item=>item.key===(preferredKey??draft?.key))??nextRoles[0];if(selected)selectRole(selected);}).catch(reason=>onMessage('error',reason instanceof Error?reason.message:'角色加载失败。')).finally(()=>setLoading(false));};
  useEffect(()=>load(),[]);

  const save=async()=>{
    if(!draft||saving||!draft.name.trim())return;
    setSaving(true);
    try{
      let saved:RoleDefinition;
      if(!draft.key){
        saved=await roleGateway.create({name:draft.name,description:draft.description,permissions:draft.permissions});
      }else{
        saved=roles.find(item=>item.key===draft.key)!;
        if(can('role.edit')) saved=await roleGateway.update(draft.key,{name:draft.name,description:draft.description});
        if(can('role.permissions.assign')) saved=await roleGateway.updatePermissions(draft.key,draft.permissions);
      }
      load(saved.key);onChanged?.();onMessage('success','角色配置已保存，新请求会立即按新权限校验。');
    }catch(reason){onMessage('error',reason instanceof Error?reason.message:'角色保存失败。');}
    finally{setSaving(false);}
  };

  const remove=async()=>{if(!deleting)return;try{await roleGateway.delete(deleting.key);setDeleting(undefined);setDraft(undefined);load();onChanged?.();onMessage('success','角色已删除。');}catch(reason){onMessage('error',reason instanceof Error?reason.message:'角色删除失败。');}};
  const toggle=(permission:Permission)=>{if(!draft||!can('role.permissions.assign'))return;setDraft({...draft,permissions:togglePermission(draft.permissions,permission)});};
  const setGroup=(items:PermissionDefinition[],selected:boolean)=>{if(!draft||!can('role.permissions.assign'))return;setDraft({...draft,permissions:setGroupPermissions(draft.permissions,items.map(item=>item.key),selected)});};
  const canCreate=can('role.create')&&can('role.permissions.assign');

  return <section className="panel role-config role-management"><div className="panel-title"><div><h2><ShieldCheck size={19}/>角色与权限</h2><p>页面入口、数据和业务按钮统一授权</p></div>{canCreate&&<button className="primary-button" onClick={()=>setDraft({name:'',description:'',permissions:['page.wallboard','monitor.view'],isSystem:false})}><Plus size={16}/>新建角色</button>}</div>
    <div className="role-workspace" aria-busy={loading}>
      <aside className="role-master"><header><span>角色列表</span><strong>{roles.length}</strong></header>{loading?<span className="loading-caption"><LoaderCircle className="spin"/>正在加载角色</span>:roles.map(role=><button key={role.key} className={draft?.key===role.key?'active':''} onClick={()=>selectRole(role)}><KeyRound/><span><strong>{role.name}</strong><small>{role.description}</small></span>{role.isSystem&&<em>内置</em>}</button>)}</aside>
      <div className="role-detail">{draft?<>
        <header className="role-detail-header"><div><span>{draft.key?'ROLE CONFIGURATION':'NEW ROLE'}</span><h3>{draft.key?draft.name||'未命名角色':'新建角色'}</h3></div><div><strong>{draft.permissions.length}</strong><small>项已授权</small></div></header>
        <div className="role-basic-form"><label><span>角色名称<strong>*</strong></span><input value={draft.name} disabled={!can('role.edit')&&!!draft.key} onChange={event=>setDraft({...draft,name:event.target.value})}/></label><label><span>职责说明</span><input value={draft.description} disabled={!can('role.edit')&&!!draft.key} onChange={event=>setDraft({...draft,description:event.target.value})}/></label></div>
        <div className="permission-groups">{groups.map(group=>{const items=catalog.filter(item=>item.group===group);const selectedCount=items.filter(item=>draft.permissions.includes(item.key)).length;return <section className="permission-group" key={group}><header><div><strong>{group}</strong><span>{selectedCount} / {items.length} 已授权</span></div>{can('role.permissions.assign')&&<div><button onClick={()=>setGroup(items,true)}>全部授权</button><button onClick={()=>setGroup(items,false)}>清空</button></div>}</header><div className="permission-card-grid">{items.map(permission=>{const selected=draft.permissions.includes(permission.key);return <button type="button" className={`permission-card ${selected?'selected':''}`} aria-pressed={selected} disabled={!can('role.permissions.assign')} key={permission.key} onClick={()=>toggle(permission.key)}><span className="permission-check" aria-hidden="true">{selected&&<Check/>}</span><strong>{permission.name}</strong><small>{permission.description}</small><code>{permission.key}</code></button>;})}</div></section>;})}</div>
        <footer className="role-detail-footer">{draft.key&&!draft.isSystem&&can('role.delete')?<button className="danger-button" onClick={()=>setDeleting(roles.find(item=>item.key===draft.key))}><Trash2/>删除角色</button>:<span/>}<button className="primary-button" disabled={saving||!draft.name.trim()||(!can('role.edit')&&!can('role.permissions.assign')&&!!draft.key)} onClick={()=>void save()}>{saving?<LoaderCircle className="spin"/>:<Save/>}保存角色</button></footer>
      </>:<div className="role-empty"><ShieldCheck/><strong>选择一个角色</strong><span>查看并配置其页面、数据和按钮权限</span></div>}</div>
    </div>
    {deleting&&<div className="zone-confirm-backdrop"><section className="zone-confirm-dialog" role="alertdialog" aria-modal="true"><div className="zone-confirm-icon"><Trash2/></div><div><span>DELETE ROLE</span><h3>删除角色？</h3><p>确定删除“{deleting.name}”吗？仍有关联用户时后端会拒绝删除。</p></div><footer><button className="secondary-button" onClick={()=>setDeleting(undefined)}>取消</button><button className="danger-button" onClick={()=>void remove()}><Trash2/>确认删除</button></footer></section></div>}
  </section>;
}
