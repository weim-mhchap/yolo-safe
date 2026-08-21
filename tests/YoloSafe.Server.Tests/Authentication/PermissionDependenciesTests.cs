using System.Reflection;
using YoloSafe.Server.Authentication;

namespace YoloSafe.Server.Tests.Authentication;

public sealed class PermissionDependenciesTests
{
    [Fact]
    public void Catalog_exposes_page_and_business_button_permissions()
    {
        var keys = YoloSafePermissions.Catalog.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "page.users", "page.roles", "alarm.evidence.view", "alarm.confirm", "alarm.false_positive",
            "camera.discover", "camera.create", "camera.edit", "camera.enable", "camera.reorder",
            "zone.edit", "zone.delete", "inference.edit", "user.create", "user.edit", "user.enable",
            "user.password.reset", "user.delete", "role.create", "role.edit", "role.permissions.assign", "role.delete"
        ];

        Assert.All(expected, key => Assert.Contains(key, keys));
    }

    [Fact]
    public void Delete_user_permission_adds_user_page_and_view_dependencies()
    {
        var expanded = Expand(["user.delete"]);

        Assert.Contains("page.users", expanded);
        Assert.Contains("user.view", expanded);
        Assert.Contains("user.delete", expanded);
    }

    [Fact]
    public void Legacy_user_management_permission_migrates_to_all_user_actions()
    {
        var expanded = Expand(["users.manage"]);

        Assert.Contains("page.users", expanded);
        Assert.Contains("user.create", expanded);
        Assert.Contains("user.edit", expanded);
        Assert.Contains("user.enable", expanded);
        Assert.Contains("user.password.reset", expanded);
        Assert.Contains("user.delete", expanded);
    }

    private static IReadOnlyList<string> Expand(IEnumerable<string> permissions)
    {
        var type = typeof(YoloSafePermissions).Assembly.GetType("YoloSafe.Server.Authentication.PermissionDependencies");
        Assert.NotNull(type);
        var method = type.GetMethod("Expand", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        return Assert.IsAssignableFrom<IReadOnlyList<string>>(method.Invoke(null, [permissions]));
    }
}
