# Web 后端架构与生产演进建议

## 当前调用链

```text
React CameraCard
  -> WebSocket /api/cameras/{id}/stream
  -> CameraRuntimeManager（并发、复用、空闲回收）
  -> OpenCvVideoSource（USB / RTSP / File）
  -> DetectionPipeline（丢旧帧、双模型推理、跟踪、报警状态机）
  -> JPEG 帧 + JSON 检测框/指标
  -> React 图片层 + 独立 SVG/CSS 方框层
```

配置、历史报警和健康检查走 REST；总体态势走 SignalR；视频帧不进入 SignalR。

## 代码边界

- `Program.cs`：依赖注入、中间件、数据库迁移和路由总装配。
- `Endpoints`：按 Health、Monitoring、Cameras、Alarms 分组的 HTTP 边界。
- `Services`：配置和大屏数据的应用编排。
- `Runtime`：摄像头生命周期、推理运行时、订阅广播和 JPEG 编码。
- `Middleware`：关联 ID、请求完成日志、统一异常响应。
- `Logging`：按日 JSONL、保留期和敏感信息脱敏。

## 已处理的边界情况

- 缺失、禁用、演示摄像头分别返回明确的 404/409，不建立空 WebSocket。
- 非 WebSocket 请求访问流地址返回 426；非白名单 Origin 返回 403。
- 浏览器断开由服务端接收循环主动发现；最后一个订阅者离开后按空闲时间停止采集和模型。
- 同一路摄像头运行时复用，容量为 1 的 latest-frame 通道防止慢浏览器造成内存增长。
- 运行时数量设上限；配置更新和删除会让旧运行时失效。
- CUDA 初始化失败时按配置回退 CPU；模型缺失时进入仅预览模式，不阻断视频。
- 分页、时间范围、处置状态和操作者输入均在 API 边界校验。
- 日志不记录视频帧、请求体或完整带凭据的流地址。

## N 路摄像头生产建议

当前 WebSocket JPEG 适合开发验证、局域网和少量摄像头。N 路生产部署建议拆成三条数据面：

1. 媒体面：摄像头 RTSP 子码流进入 MediaMTX、SRS 或 Janus，再以 WHEP/WebRTC 给浏览器。
2. 推理面：独立 Worker 按 GPU 容量消费源流，发布检测框、FPS、健康状态和报警事件。
3. 管理面：当前 ASP.NET Core 服务保留 REST、SignalR、权限、审计、配置和查询。

大屏宫格使用低码率子码流，点开单路时切主码流；不可让每个浏览器直接连接摄像头，也不可为每个观看者重复创建一套 ONNX 推理。下一阶段应增加认证授权、消息队列/事件总线、Prometheus 指标、集中日志平台和媒体网关适配器。
