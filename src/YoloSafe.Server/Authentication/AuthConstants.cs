namespace YoloSafe.Server.Authentication;

public static class YoloSafeRoles
{
    public const string Administrator = "Administrator";
    public const string Operator = "Operator";
    public const string Viewer = "Viewer";
    public static readonly string[] All = [Administrator, Operator, Viewer];
}

public static class YoloSafePermissions
{
    public const string PageWallboard = "page.wallboard";
    public const string PageAlarms = "page.alarms";
    public const string PageHistory = "page.history";
    public const string PageSettings = "page.settings";
    public const string PageUsers = "page.users";
    public const string PageRoles = "page.roles";
    public const string MonitorView = "monitor.view";
    public const string AlarmView = "alarm.view";
    public const string UserView = "user.view";
    public const string RoleView = "role.view";
    public const string AlarmEvidenceView = "alarm.evidence.view";
    public const string AlarmConfirm = "alarm.confirm";
    public const string AlarmFalsePositive = "alarm.false_positive";
    public const string HistoryExport = "history.export";
    public const string CameraDiscover = "camera.discover";
    public const string CameraCreate = "camera.create";
    public const string CameraEdit = "camera.edit";
    public const string CameraEnable = "camera.enable";
    public const string CameraReorder = "camera.reorder";
    public const string CameraDelete = "camera.delete";
    public const string ZoneEdit = "zone.edit";
    public const string ZoneDelete = "zone.delete";
    public const string InferenceEdit = "inference.edit";
    public const string UserCreate = "user.create";
    public const string UserEdit = "user.edit";
    public const string UserEnable = "user.enable";
    public const string UserPasswordReset = "user.password.reset";
    public const string UserDelete = "user.delete";
    public const string RoleCreate = "role.create";
    public const string RoleEdit = "role.edit";
    public const string RolePermissionsAssign = "role.permissions.assign";
    public const string RoleDelete = "role.delete";

    // Accepted only when migrating roles persisted by earlier releases.
    public const string LegacyAlarmEvidence = "alarm.evidence";
    public const string LegacyAlarmDisposition = "alarm.disposition";
    public const string LegacyCameraManage = "camera.manage";
    public const string LegacyZoneManage = "zone.manage";
    public const string LegacyInferenceManage = "inference.manage";
    public const string LegacyUsersManage = "users.manage";
    public const string LegacyRolesManage = "roles.manage";
    public static readonly IReadOnlyList<PermissionDefinition> Catalog =
    [
        new(PageWallboard, "页面入口", "态势大屏", "允许进入实时监控大屏"),
        new(PageAlarms, "页面入口", "报警中心", "允许进入报警中心"),
        new(PageHistory, "页面入口", "历史查询", "允许进入历史查询"),
        new(PageSettings, "页面入口", "系统配置", "允许进入设备与推理配置"),
        new(PageUsers, "页面入口", "用户管理", "允许进入用户管理页面"),
        new(PageRoles, "页面入口", "角色管理", "允许进入角色管理页面"),
        new(MonitorView, "数据查看", "实时监控数据", "读取摄像头、检测框和实时指标"),
        new(AlarmView, "数据查看", "报警记录", "查询报警列表和历史记录"),
        new(UserView, "数据查看", "用户列表", "查看用户账号和所属角色"),
        new(RoleView, "数据查看", "角色列表", "查看角色和权限目录"),
        new(AlarmEvidenceView, "报警操作", "查看证据", "查看报警原图和推理图"),
        new(AlarmConfirm, "报警操作", "确认报警", "将待处理报警确认为真实报警"),
        new(AlarmFalsePositive, "报警操作", "标记误报", "将待处理报警标记为误报"),
        new(HistoryExport, "报警操作", "导出历史", "导出历史记录 CSV"),
        new(CameraDiscover, "设备管理", "发现设备", "扫描后端主机上的 USB 摄像头"),
        new(CameraCreate, "设备管理", "添加摄像头", "新增 RTSP 或 USB 摄像头"),
        new(CameraEdit, "设备管理", "编辑摄像头", "修改摄像头名称和连接参数"),
        new(CameraEnable, "设备管理", "启停摄像头", "启用或停用摄像头"),
        new(CameraReorder, "设备管理", "调整顺序", "调整摄像头展示顺序"),
        new(CameraDelete, "设备管理", "删除摄像头", "删除摄像头及其配置"),
        new(ZoneEdit, "设备管理", "编辑区域", "新增或修改检测区域"),
        new(ZoneDelete, "设备管理", "删除区域", "删除检测区域"),
        new(InferenceEdit, "设备管理", "推理与报警", "修改模型阈值和报警规则"),
        new(UserCreate, "用户管理", "添加用户", "创建新的登录账号"),
        new(UserEdit, "用户管理", "编辑用户", "修改用户资料和所属角色"),
        new(UserEnable, "用户管理", "启停账号", "启用或停用用户账号"),
        new(UserPasswordReset, "用户管理", "重置密码", "为用户设置新的登录密码"),
        new(UserDelete, "用户管理", "删除用户", "删除非当前登录用户"),
        new(RoleCreate, "角色管理", "新建角色", "创建自定义角色"),
        new(RoleEdit, "角色管理", "编辑角色", "修改角色名称和职责说明"),
        new(RolePermissionsAssign, "角色管理", "分配权限", "修改角色的页面和按钮权限"),
        new(RoleDelete, "角色管理", "删除角色", "删除没有关联用户的自定义角色")
    ];

    public static readonly IReadOnlyList<string> All = Catalog.Select(item => item.Key).ToArray();
    public static readonly IReadOnlySet<string> Accepted = All.Concat(
    [LegacyAlarmEvidence, LegacyAlarmDisposition, LegacyCameraManage, LegacyZoneManage,
     LegacyInferenceManage, LegacyUsersManage, LegacyRolesManage]).ToHashSet(StringComparer.Ordinal);
}

public static class PermissionDependencies
{
    public static IReadOnlyList<string> Expand(IEnumerable<string> requested)
    {
        var permissions = requested.ToHashSet(StringComparer.Ordinal);
        MigrateLegacy(permissions);
        Add(permissions, [YoloSafePermissions.PageWallboard, YoloSafePermissions.PageSettings,
            YoloSafePermissions.CameraDiscover, YoloSafePermissions.CameraCreate, YoloSafePermissions.CameraEdit,
            YoloSafePermissions.CameraEnable, YoloSafePermissions.CameraReorder, YoloSafePermissions.CameraDelete,
            YoloSafePermissions.ZoneEdit, YoloSafePermissions.ZoneDelete, YoloSafePermissions.InferenceEdit], YoloSafePermissions.MonitorView);
        Add(permissions, [YoloSafePermissions.PageAlarms, YoloSafePermissions.PageHistory, YoloSafePermissions.AlarmEvidenceView,
            YoloSafePermissions.AlarmConfirm, YoloSafePermissions.AlarmFalsePositive, YoloSafePermissions.HistoryExport], YoloSafePermissions.AlarmView);
        Add(permissions, [YoloSafePermissions.UserCreate, YoloSafePermissions.UserEdit, YoloSafePermissions.UserEnable,
            YoloSafePermissions.UserPasswordReset, YoloSafePermissions.UserDelete], YoloSafePermissions.PageUsers, YoloSafePermissions.UserView);
        Add(permissions, [YoloSafePermissions.RoleCreate, YoloSafePermissions.RoleEdit, YoloSafePermissions.RolePermissionsAssign,
            YoloSafePermissions.RoleDelete], YoloSafePermissions.PageRoles, YoloSafePermissions.RoleView);
        Add(permissions, [YoloSafePermissions.PageUsers], YoloSafePermissions.UserView);
        Add(permissions, [YoloSafePermissions.PageRoles], YoloSafePermissions.RoleView);
        Add(permissions, [YoloSafePermissions.CameraDiscover, YoloSafePermissions.CameraCreate, YoloSafePermissions.CameraEdit,
            YoloSafePermissions.CameraEnable, YoloSafePermissions.CameraReorder, YoloSafePermissions.CameraDelete,
            YoloSafePermissions.ZoneEdit, YoloSafePermissions.ZoneDelete, YoloSafePermissions.InferenceEdit], YoloSafePermissions.PageSettings);
        Add(permissions, [YoloSafePermissions.AlarmEvidenceView, YoloSafePermissions.AlarmConfirm, YoloSafePermissions.AlarmFalsePositive], YoloSafePermissions.PageAlarms);
        Add(permissions, [YoloSafePermissions.HistoryExport], YoloSafePermissions.PageHistory);
        return YoloSafePermissions.All.Where(permissions.Contains).ToArray();
    }

    private static void Add(HashSet<string> permissions, IEnumerable<string> triggers, params string[] dependencies)
    {
        if (permissions.Overlaps(triggers)) permissions.UnionWith(dependencies);
    }

    private static void MigrateLegacy(HashSet<string> permissions)
    {
        if (permissions.Remove(YoloSafePermissions.LegacyAlarmEvidence)) permissions.Add(YoloSafePermissions.AlarmEvidenceView);
        if (permissions.Remove(YoloSafePermissions.LegacyAlarmDisposition)) permissions.UnionWith([YoloSafePermissions.AlarmConfirm, YoloSafePermissions.AlarmFalsePositive]);
        if (permissions.Remove(YoloSafePermissions.LegacyCameraManage)) permissions.UnionWith([YoloSafePermissions.CameraDiscover, YoloSafePermissions.CameraCreate, YoloSafePermissions.CameraEdit, YoloSafePermissions.CameraEnable, YoloSafePermissions.CameraReorder, YoloSafePermissions.CameraDelete]);
        if (permissions.Remove(YoloSafePermissions.LegacyZoneManage)) permissions.UnionWith([YoloSafePermissions.ZoneEdit, YoloSafePermissions.ZoneDelete]);
        if (permissions.Remove(YoloSafePermissions.LegacyInferenceManage)) permissions.Add(YoloSafePermissions.InferenceEdit);
        if (permissions.Remove(YoloSafePermissions.LegacyUsersManage)) permissions.UnionWith([YoloSafePermissions.UserCreate, YoloSafePermissions.UserEdit, YoloSafePermissions.UserEnable, YoloSafePermissions.UserPasswordReset, YoloSafePermissions.UserDelete]);
        if (permissions.Remove(YoloSafePermissions.LegacyRolesManage)) permissions.UnionWith([YoloSafePermissions.RoleCreate, YoloSafePermissions.RoleEdit, YoloSafePermissions.RolePermissionsAssign, YoloSafePermissions.RoleDelete]);
    }
}

public sealed record PermissionDefinition(string Key, string Group, string Name, string Description);

public static class AuthPolicies
{
    public const string Monitor = "Monitor";
    public const string AlarmView = "AlarmView";
    public const string UserView = "UserView";
    public const string RoleView = "RoleView";
}
