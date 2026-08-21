using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using YoloSafe.Core.Abstractions;
using YoloSafe.Server;
using YoloSafe.Server.Authentication;
using YoloSafe.Server.Endpoints;
using YoloSafe.Server.Runtime;
using YoloSafe.Server.Services;

namespace YoloSafe.Server.Tests.Authentication;

public sealed class EndpointPermissionTests
{
    [Theory]
    [InlineData("POST", "/api/users/", "user.create")]
    [InlineData("PUT", "/api/users/{id:guid}", "user.edit")]
    [InlineData("DELETE", "/api/users/{id:guid}", "user.delete")]
    [InlineData("POST", "/api/roles/", "role.create")]
    [InlineData("PUT", "/api/roles/{key}", "role.edit")]
    [InlineData("DELETE", "/api/roles/{key}", "role.delete")]
    [InlineData("POST", "/api/cameras/", "camera.create")]
    [InlineData("PUT", "/api/cameras/{id}", "camera.edit")]
    [InlineData("DELETE", "/api/cameras/{id}", "camera.delete")]
    [InlineData("GET", "/api/cameras/discover/usb", "camera.discover")]
    [InlineData("POST", "/api/cameras/{id}/zones", "zone.edit")]
    [InlineData("DELETE", "/api/cameras/{id}/zones/{zoneId:guid}", "zone.delete")]
    public void Mutating_endpoint_requires_its_business_permission(string method, string route, string permission)
    {
        var endpoint = Endpoints().Single(item => item.RoutePattern.RawText == route &&
            item.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

        Assert.Contains(permission, RequiredPermissions(endpoint));
    }

    [Theory]
    [InlineData("PUT", "/api/alarms/{id:guid}/confirm", "alarm.confirm")]
    [InlineData("PUT", "/api/alarms/{id:guid}/false-positive", "alarm.false_positive")]
    [InlineData("GET", "/api/alarms/{id:guid}/evidence/{variant}", "alarm.evidence.view")]
    [InlineData("PUT", "/api/roles/{key}/permissions", "role.permissions.assign")]
    [InlineData("PUT", "/api/users/{id:guid}/enabled", "user.enable")]
    [InlineData("PUT", "/api/users/{id:guid}/password", "user.password.reset")]
    [InlineData("PUT", "/api/cameras/{id}/enabled", "camera.enable")]
    [InlineData("PUT", "/api/cameras/{id}/display-order", "camera.reorder")]
    public void Sensitive_action_has_a_dedicated_authorized_endpoint(string method, string route, string permission)
    {
        var endpoint = Endpoints().Single(item => item.RoutePattern.RawText == route &&
            item.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

        Assert.Contains(permission, RequiredPermissions(endpoint));
    }

    private static IReadOnlyList<RouteEndpoint> Endpoints()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAlarmRepository>(_ => null!);
        builder.Services.AddSingleton<CameraConfigurationService>(_ => null!);
        builder.Services.AddSingleton<DetectionZoneService>(_ => null!);
        builder.Services.AddSingleton<CameraRuntimeManager>(_ => null!);
        builder.Services.AddSingleton<UserAccountService>(_ => null!);
        builder.Services.AddSingleton<RoleService>(_ => null!);
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddSingleton<ServerOptions>(_ => null!);
        var app = builder.Build();
        app.MapAlarmEndpoints();
        app.MapCameraEndpoints();
        app.MapUserEndpoints();
        app.MapRoleEndpoints();
        return ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToArray();
    }

    private static IEnumerable<string> RequiredPermissions(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>()
            .SelectMany(policy => policy.Requirements)
            .OfType<ClaimsAuthorizationRequirement>()
            .Where(requirement => requirement.ClaimType == "permission")
            .SelectMany(requirement => requirement.AllowedValues ?? []);
}
