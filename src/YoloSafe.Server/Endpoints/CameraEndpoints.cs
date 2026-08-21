using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using System.Security.Claims;
using YoloSafe.Server.Authentication;
using YoloSafe.Server.Contracts;
using YoloSafe.Server.Runtime;
using YoloSafe.Server.Services;

namespace YoloSafe.Server.Endpoints;

public static class CameraEndpoints
{
    private static readonly JsonSerializerOptions StreamJsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapCameraEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var cameras = endpoints.MapGroup("/api/cameras");
        cameras.MapGet("/", (CameraConfigurationService service, CancellationToken cancellationToken) => service.GetAllAsync(cancellationToken)).RequireAuthorization(AuthPolicies.Monitor);
        cameras.MapGet("/{id}", GetAsync).RequireAuthorization(AuthPolicies.Monitor);
        cameras.MapPost("/", CreateAsync).RequirePermission(YoloSafePermissions.CameraCreate);
        cameras.MapPut("/{id}", UpdateAsync).RequirePermission(YoloSafePermissions.CameraEdit);
        cameras.MapPut("/{id}/enabled", SetEnabledAsync).RequirePermission(YoloSafePermissions.CameraEnable);
        cameras.MapPut("/{id}/display-order", SetDisplayOrderAsync).RequirePermission(YoloSafePermissions.CameraReorder);
        cameras.MapDelete("/{id}", DeleteAsync).RequirePermission(YoloSafePermissions.CameraDelete);
        cameras.MapGet("/discover/usb", (CameraConfigurationService service) => service.DiscoverUsbDevices()).RequirePermission(YoloSafePermissions.CameraDiscover);
        cameras.MapGet("/{id}/stream", StreamAsync).RequireAuthorization(AuthPolicies.Monitor);
        cameras.MapPost("/{id}/webrtc/offer", WebRtcBoundaryAsync).RequireAuthorization(AuthPolicies.Monitor);
        cameras.MapGet("/{id}/zones", (string id, DetectionZoneService service, CancellationToken token) => service.GetAllAsync(id, token)).RequireAuthorization(AuthPolicies.Monitor);
        cameras.MapPost("/{id}/zones", CreateZoneAsync).RequirePermission(YoloSafePermissions.ZoneEdit);
        cameras.MapPut("/{id}/zones/{zoneId:guid}", UpdateZoneAsync).RequirePermission(YoloSafePermissions.ZoneEdit);
        cameras.MapDelete("/{id}/zones/{zoneId:guid}", DeleteZoneAsync).RequirePermission(YoloSafePermissions.ZoneDelete);
        return endpoints;
    }

    private static async Task<IResult> CreateZoneAsync(string id, SaveDetectionZoneRequest request,
        DetectionZoneService service, CameraRuntimeManager runtimes, CancellationToken cancellationToken)
    {
        var zone = await service.SaveAsync(id, null, request, cancellationToken);
        await runtimes.InvalidateAsync(id);
        return Results.Created($"/api/cameras/{id}/zones/{zone.Id:D}", zone);
    }

    private static async Task<DetectionZoneDto> UpdateZoneAsync(string id, Guid zoneId, SaveDetectionZoneRequest request,
        DetectionZoneService service, CameraRuntimeManager runtimes, CancellationToken cancellationToken)
    {
        var zone = await service.SaveAsync(id, zoneId, request, cancellationToken);
        await runtimes.InvalidateAsync(id);
        return zone;
    }

    private static async Task<IResult> DeleteZoneAsync(string id, Guid zoneId, DetectionZoneService service,
        CameraRuntimeManager runtimes, HttpContext context, CancellationToken cancellationToken)
    {
        var changedBy = context.User.FindFirstValue("preferred_username") ?? context.User.Identity?.Name ?? "authenticated-user";
        var deleted = await service.DeleteAsync(id, zoneId, changedBy, cancellationToken);
        if (!deleted) return Results.NotFound();
        await runtimes.InvalidateAsync(id);
        return Results.NoContent();
    }

    private static async Task<Results<Ok<CameraConfigurationDto>, NotFound>> GetAsync(
        string id, CameraConfigurationService service, CancellationToken cancellationToken)
    {
        var camera = await service.GetAsync(id, cancellationToken);
        return camera is null ? TypedResults.NotFound() : TypedResults.Ok(camera);
    }

    private static async Task<IResult> CreateAsync(
        SaveCameraRequest request, CameraConfigurationService service, CancellationToken cancellationToken)
    {
        var camera = await service.CreateAsync(request, cancellationToken);
        return Results.Created($"/api/cameras/{camera.Id}", camera);
    }

    private static async Task<CameraConfigurationDto> UpdateAsync(
        string id, SaveCameraRequest request, CameraConfigurationService service,
        CameraRuntimeManager runtimes, CancellationToken cancellationToken)
    {
        var existing = await service.GetAsync(id, cancellationToken) ?? throw new KeyNotFoundException($"Camera '{id}' was not found.");
        var camera = await service.UpdateAsync(id, request with { Enabled = existing.Enabled, DisplayOrder = existing.DisplayOrder }, cancellationToken);
        await runtimes.InvalidateAsync(id);
        return camera;
    }

    private static async Task<CameraConfigurationDto> SetEnabledAsync(
        string id, SetCameraEnabledRequest request, CameraConfigurationService service,
        CameraRuntimeManager runtimes, CancellationToken cancellationToken)
    {
        var existing = await service.GetAsync(id, cancellationToken) ?? throw new KeyNotFoundException($"Camera '{id}' was not found.");
        var camera = await service.UpdateAsync(id, ToSaveRequest(existing) with { Enabled = request.Enabled }, cancellationToken);
        await runtimes.InvalidateAsync(id);
        return camera;
    }

    private static async Task<CameraConfigurationDto> SetDisplayOrderAsync(
        string id, SetCameraDisplayOrderRequest request, CameraConfigurationService service,
        CameraRuntimeManager runtimes, CancellationToken cancellationToken)
    {
        var existing = await service.GetAsync(id, cancellationToken) ?? throw new KeyNotFoundException($"Camera '{id}' was not found.");
        var camera = await service.UpdateAsync(id, ToSaveRequest(existing) with { DisplayOrder = request.DisplayOrder }, cancellationToken);
        await runtimes.InvalidateAsync(id);
        return camera;
    }

    private static SaveCameraRequest ToSaveRequest(CameraConfigurationDto camera) =>
        new(camera.Code, camera.Name, camera.SourceType, camera.PrimaryUrl, camera.SecondaryUrl,
            camera.DeviceIndex, camera.Enabled, camera.DisplayOrder);

    private static async Task<Results<NoContent, NotFound>> DeleteAsync(
        string id, CameraConfigurationService service, CameraRuntimeManager runtimes,
        HttpContext context, CancellationToken cancellationToken)
    {
        var changedBy = context.User.FindFirstValue("preferred_username") ?? context.User.Identity?.Name ?? "authenticated-user";
        await runtimes.InvalidateAsync(id);
        return await service.DeleteAsync(id, changedBy, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();
    }

    private static async Task StreamAsync(
        string id, HttpContext context, CameraRuntimeManager runtimes,
        ServerOptions options, ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("YoloSafe.Server.CameraStream");
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            await context.Response.WriteAsJsonAsync(new { title = "WebSocket upgrade required", status = 426 });
            return;
        }
        var origin = context.Request.Headers.Origin.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(origin) && !options.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
        {
            logger.LogWarning("Rejected WebSocket origin CameraId={CameraId} Origin={Origin}", id, origin);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        CameraStreamSubscription subscription;
        try { subscription = await runtimes.SubscribeAsync(id, context.RequestAborted); }
        catch (KeyNotFoundException) { context.Response.StatusCode = StatusCodes.Status404NotFound; return; }
        catch (InvalidOperationException exception)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(new { title = "Camera stream unavailable", detail = exception.Message, status = 409 });
            return;
        }

        await using (subscription)
        using (var socket = await context.WebSockets.AcceptWebSocketAsync())
        using (var streamCancellation = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted))
        {
            try
            {
                var sendTask = SendFramesAsync(socket, subscription, streamCancellation.Token);
                var receiveTask = ObserveClientCloseAsync(socket, streamCancellation.Token);
                await Task.WhenAny(sendTask, receiveTask);
                await streamCancellation.CancelAsync();
                await Task.WhenAll(IgnoreCancellationAsync(sendTask), IgnoreCancellationAsync(receiveTask));
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
            catch (WebSocketException exception)
            {
                logger.LogInformation("WebSocket closed CameraId={CameraId} ErrorCode={ErrorCode}", id, exception.WebSocketErrorCode);
            }
            finally
            {
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "stream completed", CancellationToken.None); }
                    catch (WebSocketException) { }
                }
            }
        }
    }

    private static async Task SendFramesAsync(
        WebSocket socket, CameraStreamSubscription subscription, CancellationToken cancellationToken)
    {
        await foreach (var packet in subscription.Frames.ReadAllAsync(cancellationToken))
        {
            var metadata = JsonSerializer.SerializeToUtf8Bytes(packet.Metadata, StreamJsonOptions);
            await socket.SendAsync(metadata, WebSocketMessageType.Text, true, cancellationToken);
            await socket.SendAsync(packet.JpegBytes, WebSocketMessageType.Binary, true, cancellationToken);
        }
    }

    private static async Task ObserveClientCloseAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[256];
        while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close) return;
        }
    }

    private static async Task IgnoreCancellationAsync(Task task)
    {
        try { await task; }
        catch (OperationCanceledException) { }
    }

    private static async Task<IResult> WebRtcBoundaryAsync(
        string id, WebRtcOfferRequest _, CameraConfigurationService service, CancellationToken cancellationToken)
    {
        var camera = await service.GetAsync(id, cancellationToken);
        return camera is null ? Results.NotFound() : Results.Problem(
            statusCode: StatusCodes.Status501NotImplemented,
            title: "WebRTC/WHEP media gateway is not configured",
            detail: "The built-in transport is WebSocket JPEG. Production multi-camera deployment should configure an external WHEP/WebRTC media gateway.");
    }
}
