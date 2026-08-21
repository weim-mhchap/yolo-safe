import { apiBaseUrl, authorizedFetch, usingMockAuth, type Permission } from './authGateway';

export interface RoleDefinition { key: string; name: string; description: string; isSystem: boolean; permissions: Permission[]; }
export interface PermissionDefinition { key: Permission; group: string; name: string; description: string; }
export interface SaveRole { name: string; description: string; permissions: Permission[]; }

export const permissionCatalog: PermissionDefinition[] = [
  ['page.wallboard','页面入口','态势大屏','允许进入实时监控大屏'], ['page.alarms','页面入口','报警中心','允许进入报警中心'],
  ['page.history','页面入口','历史查询','允许进入历史查询'], ['page.settings','页面入口','系统配置','允许进入设备与推理配置'],
  ['page.users','页面入口','用户管理','允许进入用户管理页面'], ['page.roles','页面入口','角色管理','允许进入角色管理页面'],
  ['monitor.view','数据查看','实时监控数据','读取摄像头、检测框和实时指标'], ['alarm.view','数据查看','报警记录','查询报警列表和历史记录'],
  ['user.view','数据查看','用户列表','查看用户账号和所属角色'], ['role.view','数据查看','角色列表','查看角色和权限目录'],
  ['alarm.evidence.view','报警操作','查看证据','查看报警原图和推理图'], ['alarm.confirm','报警操作','确认报警','将待处理报警确认为真实报警'],
  ['alarm.false_positive','报警操作','标记误报','将待处理报警标记为误报'], ['history.export','报警操作','导出历史','导出历史记录 CSV'],
  ['camera.discover','设备管理','发现设备','扫描后端主机上的 USB 摄像头'], ['camera.create','设备管理','添加摄像头','新增 RTSP 或 USB 摄像头'],
  ['camera.edit','设备管理','编辑摄像头','修改摄像头名称和连接参数'], ['camera.enable','设备管理','启停摄像头','启用或停用摄像头'],
  ['camera.reorder','设备管理','调整顺序','调整摄像头展示顺序'], ['camera.delete','设备管理','删除摄像头','删除摄像头及其配置'],
  ['zone.edit','设备管理','编辑区域','新增或修改检测区域'], ['zone.delete','设备管理','删除区域','删除检测区域'],
  ['inference.edit','设备管理','推理与报警','修改模型阈值和报警规则'],
  ['user.create','用户管理','添加用户','创建新的登录账号'], ['user.edit','用户管理','编辑用户','修改用户资料和所属角色'],
  ['user.enable','用户管理','启停账号','启用或停用用户账号'], ['user.password.reset','用户管理','重置密码','为用户设置新的登录密码'],
  ['user.delete','用户管理','删除用户','删除非当前登录用户'],
  ['role.create','角色管理','新建角色','创建自定义角色'], ['role.edit','角色管理','编辑角色','修改角色名称和职责说明'],
  ['role.permissions.assign','角色管理','分配权限','修改角色的页面和按钮权限'], ['role.delete','角色管理','删除角色','删除没有关联用户的自定义角色']
].map(([key,group,name,description]) => ({ key: key as Permission, group, name, description }));

let mockRoles: RoleDefinition[] = [
  { key:'Administrator', name:'管理员', description:'拥有全部页面、按钮和配置权限', isSystem:true, permissions:permissionCatalog.map(item=>item.key) },
  { key:'Operator', name:'操作员', description:'负责监控、查询和报警处置', isSystem:true, permissions:['page.wallboard','page.alarms','page.history','monitor.view','alarm.view','alarm.evidence.view','alarm.confirm','alarm.false_positive','history.export'] },
  { key:'Viewer', name:'观察员', description:'只读查看大屏、报警、历史和证据', isSystem:true, permissions:['page.wallboard','page.alarms','page.history','monitor.view','alarm.view','alarm.evidence.view'] }
];

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await authorizedFetch(`${apiBaseUrl}${path}`, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } });
  if (!response.ok) { const problem = await response.json().catch(() => null) as { detail?: string; title?: string } | null; throw new Error(problem?.detail ?? problem?.title ?? `角色接口请求失败：HTTP ${response.status}`); }
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}

function replaceMock(saved: RoleDefinition) {
  mockRoles = mockRoles.map(item => item.key === saved.key ? saved : item);
  const stored=sessionStorage.getItem('yolo-safe.access-token.user');
  if(stored){const user=JSON.parse(stored);if(user.role===saved.key){user.permissions=saved.permissions;sessionStorage.setItem('yolo-safe.access-token.user',JSON.stringify(user));}}
  return saved;
}

export const roleGateway = {
  list: () => usingMockAuth ? Promise.resolve([...mockRoles]) : request<RoleDefinition[]>('/api/roles'),
  permissions: () => usingMockAuth ? Promise.resolve(permissionCatalog) : request<PermissionDefinition[]>('/api/roles/permissions'),
  create: (value: SaveRole) => {
    if (!usingMockAuth) return request<RoleDefinition>('/api/roles', { method:'POST', body:JSON.stringify(value) });
    const saved: RoleDefinition = { key:`custom-${crypto.randomUUID()}`, ...value, isSystem:false };
    mockRoles = [...mockRoles, saved]; return Promise.resolve(saved);
  },
  update: (key: string, value: Pick<SaveRole, 'name'|'description'>) => {
    if (!usingMockAuth) return request<RoleDefinition>(`/api/roles/${key}`, { method:'PUT', body:JSON.stringify(value) });
    return Promise.resolve(replaceMock({ ...mockRoles.find(item=>item.key===key)!, ...value }));
  },
  updatePermissions: (key: string, permissions: Permission[]) => {
    if (!usingMockAuth) return request<RoleDefinition>(`/api/roles/${key}/permissions`, { method:'PUT', body:JSON.stringify({ permissions }) });
    return Promise.resolve(replaceMock({ ...mockRoles.find(item=>item.key===key)!, permissions }));
  },
  delete: (key: string) => { if (!usingMockAuth) return request<void>(`/api/roles/${key}`,{method:'DELETE'}); mockRoles=mockRoles.filter(item=>item.key!==key); return Promise.resolve(); }
};
