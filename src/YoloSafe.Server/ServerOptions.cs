namespace YoloSafe.Server;

public sealed class ServerOptions
{
    public const string SectionName = "Server";

    public string DatabasePath { get; set; } = "Data/yolo-safe-server.db";

    public bool SeedDemoCameras { get; set; } = true;

    public string ModelRoot { get; set; } = "../../models";

    public string LogDirectory { get; set; } = "Data/Logs";

    public int LogRetentionDays { get; set; } = 30;

    public int JpegQuality { get; set; } = 75;

    public int StreamFramesPerSecond { get; set; } = 12;

    public int RuntimeIdleSeconds { get; set; } = 15;

    public int MaximumConcurrentCameras { get; set; } = 4;

    public string[] AllowedOrigins { get; set; } = ["http://localhost:5173", "http://127.0.0.1:5173"];

    public string JwtIssuer { get; set; } = "YoloSafe.Server";

    public string JwtAudience { get; set; } = "YoloSafe.Web";

    public string JwtSigningKey { get; set; } = "DEVELOPMENT-ONLY-CHANGE-ME-32-CHARACTER-KEY";

    public int AccessTokenMinutes { get; set; } = 480;

    public string BootstrapAdminUsername { get; set; } = "admin";

    public string BootstrapAdminPassword { get; set; } = "Admin@123456";
}
