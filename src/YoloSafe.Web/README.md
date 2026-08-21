# YOLO Safe Web

React + TypeScript 的全域安全态势大屏与管理中台前端。

## 本地运行

```powershell
cd D:\Code\Bosch\yolo-safe\src\YoloSafe.Web
pnpm install
pnpm dev
```

前端默认连接本机 `YoloSafe.Server`。先启动后端，再打开 `http://localhost:5173`。单击摄像头切换主画面，双击进入全屏。

首次本地登录账号为 `admin / Admin@123456`。生产环境不要使用该默认密码。

## 启动后端

在仓库根目录打开一个 PowerShell：

```powershell
dotnet run --project .\src\YoloSafe.Server\YoloSafe.Server.csproj -c Release
```

服务地址为 `http://localhost:5080`，健康检查为 `http://localhost:5080/health`。

## 前端配置

默认值已经指向本机后端。需要修改端口时，可复制 `.env.example` 为 `.env.local`：

```dotenv
VITE_USE_MOCK=false
VITE_API_BASE_URL=http://localhost:5080
VITE_SIGNALR_HUB_URL=http://localhost:5080/hubs/monitoring
```

前端约定以下接口：

- `GET /api/monitoring/snapshot`：加载摄像头、报警和运行指标快照。
- SignalR `/hubs/monitoring` 的 `SituationUpdated`：推送完整态势快照。
- WebSocket `/api/cameras/{cameraId}/stream`：按“JSON 元数据 + JPEG 二进制帧”接收真实视频、检测框和实时指标。
- `POST /api/cameras/{cameraId}/webrtc/offer`：预留给生产媒体网关的 SDP 边界。

`src/services/authGateway.ts` 统一保存会话并为 REST、SignalR、WebSocket 和证据图片附带访问凭证；`src/services/monitoringGateway.ts` 是监控后端接入边界。当前页面不直接依赖 WPF、OpenCV 或 ONNX Runtime。

当前已实现真实 USB/RTSP/文件采集、服务端 ONNX 推理、WebSocket JPEG 预览、检测框、SQLite 报警与 SignalR 态势推送。WebRTC 媒体网关未配置时，offer 接口会明确返回 `501`。
