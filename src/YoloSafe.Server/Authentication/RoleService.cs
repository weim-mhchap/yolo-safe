using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Authentication;

public sealed class RoleService(RoleRepository roles, TimeProvider timeProvider)
{
    public async Task SeedDefaultsAsync(CancellationToken token)
    {
        var now = timeProvider.GetUtcNow();
        await SeedAsync(YoloSafeRoles.Administrator, "管理员", "拥有全部页面、按钮和配置权限", YoloSafePermissions.All, now, token);
        await SeedAsync(YoloSafeRoles.Operator, "操作员", "负责监控、查询和报警处置",
            [YoloSafePermissions.PageWallboard, YoloSafePermissions.PageAlarms, YoloSafePermissions.PageHistory,
             YoloSafePermissions.MonitorView, YoloSafePermissions.AlarmView, YoloSafePermissions.AlarmEvidenceView,
             YoloSafePermissions.AlarmConfirm, YoloSafePermissions.AlarmFalsePositive, YoloSafePermissions.HistoryExport], now, token);
        await SeedAsync(YoloSafeRoles.Viewer, "观察员", "只读查看大屏、报警、历史和证据",
            [YoloSafePermissions.PageWallboard, YoloSafePermissions.PageAlarms, YoloSafePermissions.PageHistory,
             YoloSafePermissions.MonitorView, YoloSafePermissions.AlarmView, YoloSafePermissions.AlarmEvidenceView], now, token);
    }

    public async Task<IReadOnlyList<RoleDto>> GetAllAsync(CancellationToken token) =>
        (await roles.GetAllAsync(token)).Select(ToDto).ToArray();

    public IReadOnlyList<PermissionDefinitionDto> GetPermissionCatalog() =>
        YoloSafePermissions.Catalog.Select(item => new PermissionDefinitionDto(item.Key, item.Group, item.Name, item.Description)).ToArray();

    public async Task<RoleDto> SaveAsync(string? key, SaveRoleRequest request, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        if (request.Name.Trim().Length > 40) throw new ArgumentException("角色名称不能超过 40 个字符。");
        var unknown = request.Permissions.Except(YoloSafePermissions.Accepted, StringComparer.Ordinal).ToArray();
        if (unknown.Length > 0) throw new ArgumentException($"包含未知权限：{string.Join(',', unknown)}");
        var permissions = PermissionDependencies.Expand(request.Permissions);
        if (key == YoloSafeRoles.Administrator &&
            !new[] { YoloSafePermissions.PageSettings, YoloSafePermissions.PageUsers, YoloSafePermissions.PageRoles,
                YoloSafePermissions.UserCreate, YoloSafePermissions.UserEdit, YoloSafePermissions.UserDelete,
                YoloSafePermissions.RolePermissionsAssign }.All(permissions.Contains))
            throw new InvalidOperationException("管理员角色必须保留系统配置、用户管理和角色管理权限，避免系统被永久锁定。");
        var existing = key is null ? null : await roles.FindAsync(key, token) ?? throw new KeyNotFoundException($"Role '{key}' was not found.");
        var now = timeProvider.GetUtcNow();
        var role = new RoleDefinition(existing?.Key ?? $"custom-{Guid.NewGuid():N}", request.Name.Trim(), request.Description.Trim(),
            existing?.IsSystem ?? false, permissions, existing?.CreatedAt ?? now, now);
        await roles.SaveAsync(role, token);
        return ToDto(role);
    }

    public async Task<RoleDto> UpdateAsync(string key, UpdateRoleRequest request, CancellationToken token)
    {
        var existing = await roles.FindAsync(key, token) ?? throw new KeyNotFoundException($"Role '{key}' was not found.");
        return await SaveAsync(key, new SaveRoleRequest(request.Name, request.Description, existing.Permissions), token);
    }

    public async Task<RoleDto> UpdatePermissionsAsync(string key, UpdateRolePermissionsRequest request, CancellationToken token)
    {
        var existing = await roles.FindAsync(key, token) ?? throw new KeyNotFoundException($"Role '{key}' was not found.");
        return await SaveAsync(key, new SaveRoleRequest(existing.Name, existing.Description, request.Permissions), token);
    }

    public async Task DeleteAsync(string key, CancellationToken token)
    {
        var role = await roles.FindAsync(key, token) ?? throw new KeyNotFoundException($"Role '{key}' was not found.");
        if (role.IsSystem) throw new InvalidOperationException("系统内置角色不能删除。");
        if (await roles.CountUsersAsync(key, token) > 0) throw new InvalidOperationException("该角色仍有关联用户，不能删除。");
        await roles.DeleteAsync(key, token);
    }

    private async Task SeedAsync(string key, string name, string description, IReadOnlyList<string> permissions, DateTimeOffset now, CancellationToken token)
    {
        if (await roles.FindAsync(key, token) is not null) return;
        await roles.SaveAsync(new RoleDefinition(key, name, description, true, permissions, now, now), token);
    }

    private static RoleDto ToDto(RoleDefinition role) =>
        new(role.Key, role.Name, role.Description, role.IsSystem, PermissionDependencies.Expand(role.Permissions));
}
