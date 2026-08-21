# YoloSafe.Server 后端项目结构与职责说明

本文档说明 `src/YoloSafe.Server` 的实际项目结构、每一层的职责、核心文件之间的调用关系，以及新增后端功能时应该放在哪个位置。

## 1. 后端在整个系统中的位置

`YoloSafe.Server` 是 React Web 端的 ASP.NET Core 后端，同时也是视频采集和 YOLO 推理运行时的宿主。

```text
摄像头（USB / RTSP）
        │
        ▼
YoloSafe.Infrastructure
  视频采集、ONNX 推理、目标跟踪、报警状态机、SQLite
        │
        ▼
YoloSafe.Server
  运行时管理、REST API、WebSocket、SignalR、日志、健康检查
        │
        ├──────── REST / SignalR ────────► React 管理页面与态势指标
        └──────── WebSocket JPEG ────────► React 实时视频与检测框
```

它的主要职责包括：

1. 管理 RTSP 和 USB 摄像头配置。
2. 创建和复用每路摄像头的采集、推理、跟踪和报警管线。
3. 向浏览器发送 JPEG 视频帧、检测框和性能指标。
4. 提供报警查询、处置和证据图片接口。
5. 通过 SignalR 定时推送大屏态势快照。
6. 提供 SQLite、服务状态、GPU、显存和推理队列监控。
7. 记录带关联 ID、脱敏处理的结构化 JSON 日志。

---

## 2. 项目依赖关系

```text
YoloSafe.Server
├─ 引用 YoloSafe.Core
│  ├─ 领域模型
│  ├─ 仓储接口
│  ├─ 跟踪器
│  ├─ 报警状态机
│  └─ 手机/安全帽判断策略
└─ 引用 YoloSafe.Infrastructure
   ├─ SQLite 仓储实现
   ├─ OpenCV 视频采集
   ├─ ONNX Runtime 推理
   ├─ DetectionPipeline
   ├─ 截图存储
   └─ USB 摄像头发现
```

| 项目 | 负责什么 | 不负责什么 |
|---|---|---|
| `YoloSafe.Core` | 业务规则、领域模型、策略接口和状态转换 | HTTP、WPF、React、SQLite 具体实现 |
| `YoloSafe.Infrastructure` | 摄像头、模型、数据库、截图等技术实现 | Web 路由和浏览器协议 |
| `YoloSafe.Server` | 把 Core 和 Infrastructure 组合为可访问的 Web 服务 | 重新实现 YOLO 解码、跟踪和报警规则 |

这样的依赖方向可以避免把 HTTP、数据库或 React 概念写进核心判断逻辑。

---

## 3. 目录结构总览

```text
src/YoloSafe.Server/
├─ Program.cs
├─ ServerOptions.cs
├─ ApiExceptionHandler.cs
├─ appsettings.json
├─ YoloSafe.Server.csproj
├─ README.md
├─ Properties/
│  └─ launchSettings.json
├─ Contracts/
│  └─ MonitoringContracts.cs
├─ Endpoints/
│  ├─ EndpointRouteExtensions.cs
│  ├─ HealthEndpoints.cs
│  ├─ MonitoringEndpoints.cs
│  ├─ CameraEndpoints.cs
│  └─ AlarmEndpoints.cs
├─ Hubs/
│  └─ MonitoringHub.cs
├─ Services/
│  ├─ CameraConfigurationService.cs
│  ├─ DetectionZoneService.cs
│  ├─ SituationService.cs
│  ├─ MonitoringBroadcastService.cs
│  └─ SystemMetricsService.cs
├─ Runtime/
│  ├─ DetectionRuntimeFactory.cs
│  ├─ CameraRuntimeManager.cs
│  ├─ CameraRuntime.cs
│  ├─ CameraRuntimeModels.cs
│  └─ JpegFrameEncoder.cs
├─ Middleware/
│  ├─ CorrelationIdMiddleware.cs
│  └─ RequestLoggingMiddleware.cs
└─ Logging/
   └─ JsonFileLoggerProvider.cs
```

目录按照职责划分，而不是把全部 REST API、视频处理和数据库操作堆在 `Program.cs` 中。

---

## 4. 根目录文件

### 4.1 `Program.cs`：应用组合根

`Program.cs` 是后端启动入口，只负责“把系统组装起来”。

主要工作：

1. 读取 `ServerOptions` 配置。
2. 解析数据库和日志的绝对路径。
3. 注册 SQLite 仓储、摄像头发现、服务、运行时管理器和 SignalR。
4. 注册统一异常处理、CORS 和 WebSocket。
5. 执行 SQLite Schema 迁移。
6. 根据配置决定是否写入演示摄像头。
7. 映射所有 Endpoint 路由并启动 ASP.NET Core。

启动顺序：

```text
读取配置
  -> 注册日志与依赖注入
  -> 创建 WebApplication
  -> 注册关联 ID、请求日志、异常处理、CORS、WebSocket
  -> 执行 SQLite 迁移
  -> 可选写入演示摄像头
  -> 映射路由
  -> app.Run()
```

这里不应该直接编写摄像头 CRUD、报警查询或视频循环；这些职责分别属于 `Endpoints`、`Services` 和 `Runtime`。

### 4.2 `ServerOptions.cs`：后端配置模型

对应 `appsettings.json` 中的 `Server` 节点。

| 配置项 | 作用 |
|---|---|
| `DatabasePath` | SQLite 数据库文件位置 |
| `SeedDemoCameras` | 数据库为空时是否生成演示摄像头 |
| `ModelRoot` | `PersonPhone` 和 `SafetyHelmet` 固定模型目录 |
| `LogDirectory` | JSONL 日志目录 |
| `LogRetentionDays` | 日志保留天数，限制为 1～365 天 |
| `JpegQuality` | WebSocket 预览 JPEG 编码质量 |
| `StreamFramesPerSecond` | 发送给浏览器的最大预览帧率 |
| `RuntimeIdleSeconds` | 最后一个订阅者离开后，摄像头运行时延迟关闭时间 |
| `MaximumConcurrentCameras` | 同时运行的视频推理管线数量上限 |
| `AllowedOrigins` | 允许访问 REST、SignalR 和 WebSocket 的前端来源 |

### 4.3 `ApiExceptionHandler.cs`：统一异常响应

将内部异常转换成统一的 HTTP Problem Details：

| 异常 | HTTP 状态码 | 表达含义 |
|---|---:|---|
| `ArgumentException` | 400 | 请求参数不合法 |
| `KeyNotFoundException` | 404 | 摄像头或资源不存在 |
| SQLite 外键冲突 | 409 | 数据仍被其他记录引用 |
| 其他异常 | 500 | 服务内部错误 |

500 响应不会把完整异常堆栈返回浏览器，只提示用户查看服务日志；详细堆栈写入后端日志。

### 4.4 配置与项目文件

| 文件 | 作用 |
|---|---|
| `appsettings.json` | 正式运行时的监听地址、数据库、日志、模型和视频参数 |
| `Properties/launchSettings.json` | Visual Studio 和 `dotnet run` 的开发启动配置 |
| `YoloSafe.Server.csproj` | ASP.NET Core 项目定义及 Core、Infrastructure 项目引用 |
| `README.md` | 快速启动、主要接口和传输边界说明 |

---

## 5. `Contracts`：Web 边界数据结构

`Contracts/MonitoringContracts.cs` 定义 REST、SignalR 和 WebSocket 对外传输的 DTO。

| DTO | 作用 |
|---|---|
| `DetectionBoxDto` | 检测框标签、置信度、归一化位置、尺寸和危险级别 |
| `CameraViewDto` | 大屏单路摄像头状态、FPS、延迟、检测框和已启用检测区域 |
| `DetectionZoneDto` / `ZonePointDto` | 检测区域、归一化多边形顶点和区域所绑定的安全策略 |
| `SaveDetectionZoneRequest` | 可视化区域编辑器保存区域时的请求体 |
| `AlarmEventDto` | 报警类型、时间、置信度、持续时间、处置状态和证据路径 |
| `SituationSnapshotDto` | 大屏总体摄像头、报警、GPU、显存、队列和服务健康快照 |
| `CameraConfigurationDto` | 摄像头管理页面读取的完整配置 |
| `SaveCameraRequest` | 新增或编辑摄像头时的请求体 |
| `DiscoveredCameraDto` | 本机 DirectShow USB 摄像头序号与真实设备名称 |
| `PagedResult<T>` | 报警分页结果 |
| `SetDispositionRequest` | 确认报警或标记误报的请求 |
| `WebRtcOfferRequest` | 预留的 WebRTC/WHEP 协商边界 |
| `StreamFrameMetadataDto` | 每个 JPEG 视频帧之前发送的 JSON 元数据 |

DTO 的作用是稳定 Web 协议，避免把数据库实体或内部 Pipeline 对象直接暴露给前端。

---

## 6. `Endpoints`：HTTP、WebSocket 和 SignalR 路由层

Endpoint 层只处理协议边界：读取参数、校验输入、选择状态码、调用 Service 或 Runtime。它不应该实现数据库 SQL 或 YOLO 推理。

### 6.1 `EndpointRouteExtensions.cs`

统一注册四组路由：

```text
Health -> Monitoring -> Cameras -> Alarms
```

新增新的业务路由组时，应创建独立 `XxxEndpoints.cs`，再在这里注册。

### 6.2 `HealthEndpoints.cs`

| 方法与路由 | 作用 |
|---|---|
| `GET /` | 返回服务名称、版本、SignalR 地址和视频传输方式 |
| `GET /health` | 执行 `SELECT 1`，验证服务和 SQLite 是否可用 |

### 6.3 `MonitoringEndpoints.cs`

| 方法与路由 | 作用 |
|---|---|
| `GET /api/monitoring/snapshot` | 获取一次完整大屏态势快照 |
| `/hubs/monitoring` | 建立 SignalR 连接，接收周期性态势更新 |

### 6.4 `CameraEndpoints.cs`

| 方法与路由 | 作用 |
|---|---|
| `GET /api/cameras` | 查询全部摄像头配置 |
| `GET /api/cameras/{id}` | 查询单个摄像头 |
| `POST /api/cameras` | 新增 RTSP 或 USB 摄像头 |
| `PUT /api/cameras/{id}` | 修改摄像头，并使旧运行时失效 |
| `DELETE /api/cameras/{id}` | 删除摄像头配置并停止对应运行时 |
| `GET /api/cameras/discover/usb` | 枚举 Windows DirectShow 摄像头名称和设备序号 |
| `GET /api/cameras/{id}/zones` | 查询某路摄像头的检测区域 |
| `POST /api/cameras/{id}/zones` | 新增检测区域 |
| `PUT /api/cameras/{id}/zones/{zoneId}` | 修改区域名称、状态、形状和应用策略 |
| `DELETE /api/cameras/{id}/zones/{zoneId}` | 删除检测区域 |
| `GET /api/cameras/{id}/stream` | 升级为 WebSocket，发送 JSON 元数据和 JPEG 帧 |
| `POST /api/cameras/{id}/webrtc/offer` | 预留 WebRTC 边界；当前未配置媒体网关时返回 501 |

WebSocket 每一帧发送两条消息：

```text
消息 1：Text/Binary JSON 元数据
  FrameId、CapturedAt、Width、Height、Boxes、FPS、Latency、DroppedFrames

消息 2：Binary JPEG
  与上一条元数据属于同一视频帧
```

接口还处理以下边界：

- 普通 HTTP 访问流接口返回 426。
- Origin 不在白名单时返回 403。
- 摄像头不存在返回 404。
- 摄像头禁用、演示源或超过运行时上限返回 409。
- 浏览器关闭连接后释放订阅。

### 6.5 `AlarmEndpoints.cs`

| 方法与路由 | 作用 |
|---|---|
| `GET /api/alarms` | 按摄像头、类型、状态和时间范围分页查询报警 |
| `PUT /api/alarms/{id}/disposition` | 将报警标记为已确认或误报 |
| `GET /api/alarms/{id}/evidence/original` | 获取报警原始截图 |
| `GET /api/alarms/{id}/evidence/inference` | 获取带检测框和置信度的推理截图 |

证据接口会把数据库相对路径限制在 `Data` 目录内，防止通过 `../` 读取任意服务器文件。

---

## 7. `Services`：应用编排层

Service 层负责把仓储、运行时和 DTO 组合成一个完整用例。

### 7.1 `CameraConfigurationService.cs`

负责摄像头配置用例：

- 从 `IConfigurationRepository` 读取和保存视频源。
- 在 RTSP 与 USB 配置之间做字段转换。
- 验证名称、源类型、RTSP 地址和 USB DeviceIndex。
- 保存显示编码、备用地址、设备序号、演示标记和显示顺序。
- 调用 `ICameraDeviceEnumerator` 发现 USB 摄像头真实名称。
- 写入配置审计记录。
- 数据库为空时生成演示摄像头。

它不直接打开摄像头；真正的视频采集由 `CameraRuntimeManager` 在浏览器订阅时按需启动。

### 7.2 `SituationService.cs`

负责生成大屏的聚合快照：

1. 读取所有已启用摄像头。
2. 从 `CameraRuntimeManager` 获取每路实时状态、FPS、延迟和检测框。
3. 查询报警并转换为前端 DTO。
4. 统计在线摄像头、当前报警和今日报警。
5. 计算平均推理 FPS 和平均端到端延迟。
6. 汇总 GPU、显存、推理队列、运行时长和服务健康。

这是大屏数据的单一汇总入口，REST 首次加载和 SignalR 后续推送使用同一套计算逻辑。

### 7.3 `DetectionZoneService.cs`

负责可视化检测区域配置：校验摄像头、区域名称、至少三个顶点、坐标范围、策略类型和多边形自相交，将区域及其 `Phone` / `Helmet` 策略绑定保存到 SQLite，并写入审计日志。区域保存或删除后，Endpoint 会使对应摄像头运行时失效；浏览器重新订阅时，`DetectionRuntimeFactory` 会加载新区域。

区域坐标始终保存为相对原始画面的 `0～1` 归一化坐标。前端左右反转只换算绘制和展示坐标，不会修改数据库里的真实区域。

### 7.4 `MonitoringBroadcastService.cs`

这是 ASP.NET Core `BackgroundService`：

```text
每 2 秒
  -> SituationService.GetSnapshotAsync()
  -> SignalR Clients.All.SendAsync("SituationUpdated", snapshot)
```

它只推送结构化态势数据，不通过 SignalR 传输 JPEG 图片，以免大视频数据阻塞管理消息。

### 7.5 `SystemMetricsService.cs`

负责大屏运行健康指标：

- 使用进程运行时间计算“稳定运行时间”。
- 通过 `nvidia-smi` 读取 NVIDIA GPU 利用率和显存。
- GPU 采样缓存 10 秒，避免每次 2 秒广播都启动外部进程。
- 采样超时 3 秒时终止外部进程。
- 没有 NVIDIA GPU、驱动或命令时返回明确的不可用状态。

该服务不伪造 GPU 数据；非 NVIDIA 环境显示 `N/A`。

---

## 8. `Runtime`：视频和推理运行时层

Runtime 是后端最核心的实时部分，负责一条摄像头从“尚未启动”到“采集、推理、推送、空闲关闭”的完整生命周期。

### 8.1 `DetectionRuntimeFactory.cs`

负责为摄像头创建完整 `DetectionPipeline`：

```text
CameraConfigurationDto
  -> 创建 USB 或 RTSP VideoSource
  -> 加载 PersonPhone 与 SafetyHelmet 固定模型
  -> 创建 ONNX DetectionModel
  -> 加载 SQLite 中的策略配置
  -> 创建 LatestFrameBuffer
  -> 创建 IOU Tracker
  -> 创建 AlarmStateMachine
  -> 注入 Proximity / HeadCoverage / Disabled 策略
  -> 注入 AlarmRepository 与 SnapshotStore
  -> 返回 DetectionPipeline
```

边界行为：

- 两个模型都存在且可用时执行真实推理。
- CUDA 不可用时允许回退 CPU。
- 任一模型缺失或不可用时进入 `preview-only`，视频仍能显示，但不会产生检测结果。
- 模型只加载并缓存一份描述，避免每路摄像头重复验证模型包。

### 8.2 `CameraRuntimeManager.cs`

管理所有摄像头运行时，是运行时注册表和生命周期总入口。

主要职责：

- 使用线程安全字典按 `CameraId` 保存运行时。
- 同一路摄像头的多个浏览器订阅复用同一套采集和推理管线。
- 限制最大并发运行摄像头数量。
- 配置更新或删除时使旧运行时失效并释放资源。
- 最后一个订阅者离开后触发空闲回收。
- 汇总所有活动管线的推理队列深度和容量。

没有浏览器订阅时，普通真实摄像头不会自动启动，从而避免无人观看时持续消耗 GPU；这也意味着当前架构的推理生命周期与 WebSocket 订阅有关。

### 8.3 `CameraRuntime.cs`

代表“一路已经运行的摄像头”。

内部包含：

- 一个 `DetectionPipeline`。
- 一个容量为 1 的待编码预览帧通道。
- 多个浏览器订阅者的 capacity-one 通道。
- 最新检测框、运行指标和 JPEG 数据包。
- 启动、停止、订阅、空闲关闭和资源释放逻辑。

关键事件：

| Pipeline 事件 | CameraRuntime 的处理 |
|---|---|
| `PreviewAvailable` | 按 `StreamFramesPerSecond` 限流后进入 JPEG 编码通道 |
| `OverlayAvailable` | 更新检测框，并根据危险框切换 online/alarm 状态 |
| `HealthChanged` | 更新连接中、在线、离线等状态并写日志 |
| `MetricsChanged` | 更新预览 FPS、推理 FPS、延迟、丢帧和队列深度 |

采用 capacity-one/latest-value 的原因是实时监控应优先展示最新帧。如果浏览器或编码速度跟不上，系统丢弃旧帧，而不是无限积压造成延迟和内存增长。

### 8.4 `CameraRuntimeModels.cs`

定义运行时内部数据结构：

| 类型 | 作用 |
|---|---|
| `CameraRuntimeSnapshot` | 当前状态、指标、队列和检测框的线程安全快照 |
| `CameraStreamPacket` | 一帧 JSON 元数据和 JPEG 字节 |
| `CameraStreamSubscription` | 浏览器订阅的读取器及幂等释放回调 |
| `InferenceQueueSnapshot` | 所有活动运行时队列的汇总值 |

### 8.5 `JpegFrameEncoder.cs`

把 Pipeline 提供的 RGB 预览帧编码成浏览器可显示的 JPEG，并使用 `JpegQuality` 控制质量与带宽。

检测框不烧录进 JPEG，而是作为归一化坐标随 JSON 元数据发送，前端再独立叠加。这样可以避免左右镜像画面时文字也被镜像，并允许前端自由切换检测框样式。

---

## 9. `Hubs`：SignalR 实时通知

`MonitoringHub.cs` 当前是一个无额外方法的 SignalR Hub，主要作为连接端点。

真正的推送由 `MonitoringBroadcastService` 完成。前端连接 `/hubs/monitoring` 后监听 `SituationUpdated`，不需要不断轮询 REST API。

SignalR 负责低频结构化数据，WebSocket 负责高频 JPEG 视频，两者分开可以避免报警和状态更新被大图片阻塞。

---

## 10. `Middleware`：请求横切处理

### 10.1 `CorrelationIdMiddleware.cs`

为每个请求设置 `X-Correlation-ID`：

- 接受长度不超过 64 的字母、数字、`-`、`_`。
- 未提供或格式不合法时生成新的 GUID。
- 写入响应头、`TraceIdentifier`、Activity Tag 和日志 Scope。

排查问题时，可以使用同一个 Correlation ID 关联浏览器请求、API 日志和异常日志。

### 10.2 `RequestLoggingMiddleware.cs`

记录每次请求的：

- HTTP 方法和路径。
- 响应状态码。
- 总耗时。
- 客户端 IP。
- 未处理异常。

日志级别规则：成功为 Information，4xx 为 Warning，5xx 或异常为 Error。

---

## 11. `Logging`：结构化文件日志

`JsonFileLoggerProvider.cs` 将日志写入：

```text
Data/Logs/yolo-safe-server-YYYYMMDD.jsonl
```

每行是一个独立 JSON，包含：

- UTC 时间。
- 日志级别。
- Category 和 EventId。
- 格式化消息。
- Correlation ID 等结构化属性。
- 异常类型和异常堆栈。

安全和稳定性处理：

- 对 RTSP 用户名、密码、token、secret、API key 脱敏。
- ASP.NET RuntimeMethodInfo 等不可序列化对象只记录安全字符串，日志失败不会中断 API。
- 按天生成文件并清理超过保留期的日志。
- 使用 `FileShare.ReadWrite`，运行时仍可读取日志。

---

## 12. 三条核心调用链

### 12.1 摄像头配置调用链

```text
React 系统配置
  -> REST /api/cameras
  -> CameraEndpoints
  -> CameraConfigurationService
  -> IConfigurationRepository
  -> SQLite VideoSources / AuditLogs
  -> CameraRuntimeManager.InvalidateAsync（编辑或删除时）
```

### 12.2 实时视频与推理调用链

```text
React CameraCard
  -> WebSocket /api/cameras/{id}/stream
  -> CameraEndpoints.StreamAsync
  -> CameraRuntimeManager.SubscribeAsync
  -> DetectionRuntimeFactory（首次订阅时）
  -> OpenCvVideoSource（USB / RTSP）
  -> DetectionPipeline
     -> LatestFrameBuffer
     -> PersonPhone ONNX
     -> SafetyHelmet ONNX
     -> Tracker
     -> Strategy
     -> AlarmStateMachine
     -> AlarmRepository / SnapshotStore
  -> CameraRuntime
  -> JSON Metadata + JPEG
  -> React 视频画面 + 检测框叠加层
```

### 12.3 大屏态势调用链

```text
首次打开页面
  -> GET /api/monitoring/snapshot
  -> SituationService

后续实时更新
  -> MonitoringBroadcastService（每 2 秒）
  -> SituationService
  -> MonitoringHub
  -> SignalR SituationUpdated
  -> React 更新指标、状态和报警列表
```

---

## 13. 数据与文件位置

默认相对 `YoloSafe.Server` 的 Content Root 解析：

| 数据 | 默认位置 | 作用 |
|---|---|---|
| SQLite | `Data/yolo-safe-server.db` | 摄像头配置、策略、报警、审计等 |
| 日志 | `Data/Logs/` | 后端结构化 JSONL 日志 |
| 报警证据 | `Data/...` | 原始截图和带框推理截图 |
| 模型 | `../../models` | `PersonPhone` 和 `SafetyHelmet` 固定 ONNX 模型包 |

生产部署时应把数据库、日志和证据目录放在可持久化磁盘，并配置备份与磁盘容量监控。

---

## 14. 新功能应该放在哪里

| 新需求 | 推荐位置 |
|---|---|
| 新增 REST 路由组 | `Endpoints/XxxEndpoints.cs` |
| 新增请求或响应字段 | `Contracts`，再由 Service 映射 |
| 编排多个仓储或运行时 | `Services` |
| 新的视频传输协议 | `Runtime` + 独立 Endpoint |
| 新的后台周期任务 | `Services` 中实现 `BackgroundService` |
| 新的业务判断规则 | `YoloSafe.Core/Strategies`，不要放在 Server |
| 新的数据库访问 | `YoloSafe.Core` 定义接口，`YoloSafe.Infrastructure` 实现 |
| 新的日志字段和脱敏规则 | `Logging` |
| 所有请求都需要的处理 | `Middleware` |
| 新的配置项 | `ServerOptions` + `appsettings.json` |

---

## 15. 当前边界与后续演进

当前实现适合本机、局域网和少量摄像头的第一版：

- 视频使用 WebSocket JPEG，简单可靠，但多路高清场景下带宽和浏览器解码开销高。
- WebRTC 路由只是明确的 501 边界，尚未接入 MediaMTX、SRS 或 Janus。
- 摄像头运行时按浏览器订阅启动；如果要求无人观看时也持续检测报警，需要把运行时生命周期改为后端常驻调度。
- 当前没有独立的 `YoloSafe.Server.Tests` 项目；后续应补充 Endpoint 集成测试、WebSocket 协议测试和系统指标测试。
- 当前未接入认证授权；生产环境必须为配置、报警处置和证据接口增加用户身份、角色和权限校验。
- N 路生产部署建议把媒体面、推理面和管理面拆开，避免每个浏览器连接都承担源流解码压力。

更高并发的演进建议见 `docs/architecture/web-backend.md`。
