using System.Text.Json.Serialization;
using YoloSafe.Core.Abstractions;
using YoloSafe.Server.Authentication;
using YoloSafe.Infrastructure.Persistence;
using YoloSafe.Infrastructure.Video;
using YoloSafe.Server;
using YoloSafe.Server.Endpoints;
using YoloSafe.Server.Logging;
using YoloSafe.Server.Middleware;
using YoloSafe.Server.Runtime;
using YoloSafe.Server.Services;

var builder = WebApplication.CreateBuilder(args);
var serverOptions = builder.Configuration.GetSection(ServerOptions.SectionName).Get<ServerOptions>() ?? new ServerOptions();
var databasePath = ResolvePath(builder.Environment.ContentRootPath, serverOptions.DatabasePath);
var logDirectory = ResolvePath(builder.Environment.ContentRootPath, serverOptions.LogDirectory);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddProvider(new JsonFileLoggerProvider(logDirectory, serverOptions.LogRetentionDays));
builder.Services.AddSingleton(serverOptions);
builder.Services.AddSingleton(new SqliteDatabase(databasePath));
builder.Services.AddSingleton<IConfigurationRepository, ConfigurationRepository>();
builder.Services.AddSingleton<IAlarmRepository, AlarmRepository>();
builder.Services.AddSingleton<ICameraDeviceEnumerator, DirectShowCameraDeviceEnumerator>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<CameraConfigurationService>();
builder.Services.AddSingleton<DetectionZoneService>();
builder.Services.AddSingleton<PasswordHashService>();
builder.Services.AddSingleton<UserAccountRepository>();
builder.Services.AddSingleton<RoleRepository>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<YoloSafe.Server.Authentication.AuthenticationService>();
builder.Services.AddSingleton<UserAccountService>();
builder.Services.AddSingleton<RoleService>();
builder.Services.AddSingleton<DetectionRuntimeFactory>();
builder.Services.AddSingleton<JpegFrameEncoder>();
builder.Services.AddSingleton<CameraRuntimeManager>();
builder.Services.AddSingleton<SystemMetricsService>();
builder.Services.AddSingleton<SituationService>();
builder.Services.AddSignalR();
builder.Services.AddHostedService<MonitoringBroadcastService>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddAuthentication(TokenAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, TokenAuthenticationHandler>(TokenAuthenticationHandler.SchemeName, _ => { });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AuthPolicies.Monitor, policy => policy.RequireClaim("permission", YoloSafePermissions.MonitorView));
    options.AddPolicy(AuthPolicies.AlarmView, policy => policy.RequireClaim("permission", YoloSafePermissions.AlarmView));
    options.AddPolicy(AuthPolicies.UserView, policy => policy.RequireClaim("permission", YoloSafePermissions.UserView));
    options.AddPolicy(AuthPolicies.RoleView, policy => policy.RequireClaim("permission", YoloSafePermissions.RoleView));
});
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddCors(options => options.AddPolicy("WebClient", policy =>
    policy.WithOrigins(serverOptions.AllowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler();
app.UseCors("WebClient");
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.UseAuthentication();
app.UseAuthorization();

await new SchemaMigrator(app.Services.GetRequiredService<SqliteDatabase>()).MigrateAsync();
await app.Services.GetRequiredService<RoleService>().SeedDefaultsAsync(CancellationToken.None);
if (serverOptions.SeedDemoCameras)
    await app.Services.GetRequiredService<CameraConfigurationService>().SeedDemoAsync(CancellationToken.None);
await app.Services.GetRequiredService<YoloSafe.Server.Authentication.AuthenticationService>().SeedAdminAsync(serverOptions, CancellationToken.None);

app.MapYoloSafeEndpoints();
app.UseDefaultFiles();
app.UseStaticFiles();
app.Map("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html").AllowAnonymous();
app.Run();

static string ResolvePath(string contentRoot, string configuredPath) => Path.GetFullPath(
    Path.IsPathRooted(configuredPath) ? configuredPath : Path.Combine(contentRoot, configuredPath));

public partial class Program;
