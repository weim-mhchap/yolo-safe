# YoloSafe.Server

YOLO Safe 的 ASP.NET Core 后端服务，负责 SQLite 配置、USB/RTSP/文件采集、ONNX 推理、报警持久化、实时帧传输和 SignalR 态势推送。

完整目录结构、文件职责和调用链见 [`docs/architecture/backend-project-structure.md`](../../docs/architecture/backend-project-structure.md)。

## 启动

在仓库根目录运行：

```powershell
dotnet run --project .\src\YoloSafe.Server\YoloSafe.Server.csproj -c Release
```

服务监听 `http://localhost:5080`：

- `GET /health`：服务和 SQLite 健康检查。
- `POST /api/auth/login`：账号密码登录并签发 Bearer Token。
- `GET /api/auth/me`：获取当前登录用户、角色与权限。
- `/api/users`：按“用户管理”权限维护用户账号。
- `/api/roles`：按“角色管理”权限维护角色及页面、按钮、配置动作权限矩阵。
- `GET /api/monitoring/snapshot`：大屏态势快照。
- `/api/cameras`：摄像头配置增删改查。
- `GET /api/cameras/discover/usb`：发现当前 Windows 主机的 DirectShow 摄像头。
- `GET /api/cameras/{id}/stream`：WebSocket 实时流；每帧先发送 JSON 元数据，再发送 JPEG 二进制数据。
- `GET /api/alarms`：报警分页查询。
- `/hubs/monitoring`：SignalR 态势推送。

开发环境首次启动会在 `Data/yolo-safe-server.db` 中创建演示摄像头。可在 `appsettings.json` 中将 `SeedDemoCameras` 改为 `false`。

用户表为空时会创建本地初始管理员 `admin / Admin@123456`。该凭证仅用于首次本地启动，登录后应立即在“系统配置 → 用户与角色”中修改密码；生产或 Docker 部署必须通过环境变量覆盖初始密码和 JWT 签名密钥。

内置管理员、操作员、观察员只是初始角色，管理员还可以创建自定义角色。权限可细分到页面入口、数据读取、查看证据、报警处置、历史导出、摄像头、区域、推理、用户和角色管理。REST、SignalR 和视频 WebSocket 均由后端执行同一套权限检查；角色权限变更会对既有 Token 的下一次请求立即生效。

Docker Compose 部署见 [`docs/deployment/docker-compose.md`](../../docs/deployment/docker-compose.md)。

## 分层与日志

`Program.cs` 只负责组合根。REST 路由位于 `Endpoints`，运行时位于 `Runtime`，业务编排位于 `Services`，横切能力位于 `Middleware` 和 `Logging`。

每个请求会获得 `X-Correlation-ID`，并写入按日滚动的 JSON Lines 日志：

```text
Data/Logs/yolo-safe-server-YYYYMMDD.jsonl
```

日志包含请求耗时、状态码、摄像头 ID、运行时状态、模型摘要、订阅数、FPS、延迟、丢帧和异常。RTSP 凭据以及 password/token/secret/api-key 会被脱敏；默认保留 30 天。不要记录请求体、完整 RTSP URL 或图片二进制。

## 传输边界

内置 WebSocket JPEG 用于本机、局域网和少量摄像头的第一版。生产环境的 N 路大屏建议使用 MediaMTX、SRS 或 Janus 将摄像头子码流转为 WHEP/WebRTC；推理服务只消费一路源流并发布结构化检测结果，避免每个浏览器重复拉取和解码 RTSP。`/api/cameras/{id}/webrtc/offer` 在未配置媒体网关时返回 `501`，不会伪造 SDP。
