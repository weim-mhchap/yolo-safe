# YOLO Safe 技术栈与职责

本文档说明项目中每项主要技术的实际职责、所在层和边界。版本以当前 `Directory.Packages.props` 和项目文件为准。

## 1. 技术栈总览

| 技术 | 当前版本/目标 | 所在项目 | 在本系统中的职责 |
|---|---:|---|---|
| .NET | 9 / `net9.0-windows` | 全部 | 运行时、异步任务、内存管理、文件和进程能力 |
| C# | 随 .NET 9 SDK | 全部 | 业务、基础设施和桌面端主要开发语言 |
| WPF | .NET 9 内置 | `YoloSafe.App` | Windows 桌面界面、数据绑定、样式、图像和覆盖层呈现 |
| CommunityToolkit.Mvvm | 8.4.2 | `YoloSafe.App` | Observable 属性、命令生成、MVVM 状态管理 |
| OpenCvSharp4.Windows | 4.13.0.20260627 | `YoloSafe.Infrastructure` | RTSP/USB/文件视频打开、解码、帧格式转换 |
| ONNX Runtime GPU | 1.28.0 | `YoloSafe.Infrastructure` | 加载并执行 ONNX 模型，使用 CUDA 或 CPU |
| Microsoft.Data.Sqlite | 9.0.18 | `YoloSafe.Infrastructure` | 本地配置快照、报警历史和人工处置持久化 |
| NLog | 6.1.4 | `YoloSafe.App`、`Infrastructure` | 启动、运行和异常日志 |
| xUnit | 2.9.3 | `tests` | 自动化单元测试和集成测试 |
| Microsoft.NET.Test.Sdk | 18.8.1 | `tests` | 测试发现与执行 |
| coverlet.collector | 10.0.1 | Core/Infrastructure 测试 | 测试覆盖率采集能力 |

项目固定为 Windows x64：

```text
TargetFramework = net9.0-windows
RuntimeIdentifier = win-x64
PlatformTarget = x64
Nullable = enable
ImplicitUsings = enable
```

## 2. .NET 9 与 C#

### 职责

- 承载 WPF 桌面应用和后台检测任务；
- 使用 `async/await` 管理视频读取、推理、SQLite 和程序退出；
- 使用 `CancellationToken` 传播连接、断开和退出取消；
- 使用接口与依赖注入式手工组装隔离模型、数据库和设备；
- 使用 `IDisposable`/`IAsyncDisposable` 释放 OpenCV、ONNX 会话、图像帧和后台任务。

### 项目中的关键选择

- 仅支持 Windows，因为 WPF、摄像头后端和桌面交互均为 Windows 场景；
- 固定 x64，避免 OpenCV 和 ONNX 原生库架构不一致；
- 启用可空引用检查，降低设备、模型和查询结果为空造成的运行错误；
- NuGet 版本集中放在 `Directory.Packages.props`，各项目只声明包名。

### 不负责什么

.NET 本身不识别视频目标。目标识别由 ONNX 模型执行，视频解码由 OpenCV 完成，行为判断由项目自己的领域代码完成。

## 3. WPF

### 职责

- 构建主窗口、截图预览窗口和自定义消息框；
- 通过 Binding 将 ViewModel 状态显示到控件；
- 使用 `Image` 展示实时 BGR 帧转换后的 `BitmapSource`；
- 使用 `Canvas`/`ItemsControl` 在画面上绘制检测框和状态文字；
- 使用资源字典统一深色工业主题；
- 使用 Dispatcher 将后台视频和推理事件安全更新到 UI 线程。

### 关键文件

| 文件 | 职责 |
|---|---|
| `App.xaml` | 应用资源与主题入口 |
| `MainWindow.xaml` | 实时监控、历史、设置三个页面 |
| `DarkTheme.xaml` | 控件颜色、尺寸、交互状态和 DataGrid 样式 |
| `NormalizedCoordinateConverter.cs` | 归一化检测坐标到画布像素坐标 |

### 镜像显示的边界

左右镜像是 WPF 显示层功能：

- `Image.RenderTransform` 只翻转实时图像；
- 检测框用镜像后的横坐标重新定位；
- 标签文字不进行 `ScaleX=-1`，因此仍可正常阅读；
- ONNX 输入和报警证据图不被显示设置修改。

## 4. CommunityToolkit.Mvvm

### 职责

- `[ObservableProperty]` 生成属性和变更通知；
- `[RelayCommand]`/异步命令将按钮操作映射到 ViewModel 方法；
- `ObservableObject` 为页面提供统一属性通知基础。

### 项目中的使用位置

- `MainViewModel`：页面导航；
- `LiveMonitorViewModel`：连接、断开、预览、检测框、运行指标和实时报警；
- `AlarmHistoryViewModel`：查询条件、分页、处置和截图操作；
- `SettingsViewModel`：摄像头识别、配置编辑和保存；
- `ZoneEditorViewModel`：归一化检测区域点编辑。

### 不负责什么

MVVM Toolkit 不创建依赖注入容器，也不执行 ONNX 推理。当前项目由 `AppBootstrapper` 手工完成对象组装，这使单路桌面程序的启动关系更直接。

## 5. OpenCvSharp

### 职责

- 打开 RTSP 地址、本地文件和 USB 摄像头；
- 选择 FFmpeg、Media Foundation 或 DirectShow 后端；
- 将输入解码为图像帧；
- 将灰度、BGR 或 BGRA 输入统一转换为 BGR 三通道；
- 获取视频文件媒体位置，并设置 RTSP 打开/读取超时。

### 后端分工

| 输入类型 | 主要后端 | 行为 |
|---|---|---|
| RTSP | FFmpeg | 失败后按重连策略再次打开 |
| USB 摄像头 | Media Foundation / DirectShow | 结合 Windows 设备枚举和后端回退 |
| 本地文件 | FFmpeg | 播放结束后标记完成，不按断流重连 |

### 与帧率的关系

OpenCV 负责取帧，但界面的“预览 FPS”是程序实际接收并处理到的帧率，不一定等于摄像头标称 FPS。USB 带宽、分辨率、后端、像素复制、UI 调度和整机负载都会影响实际值。

### 不负责什么

OpenCV 在本项目中不执行业务报警判断，也不负责 ONNX 输出解释。

## 6. ONNX Runtime GPU

### 职责

- 创建 `InferenceSession`；
- 根据设置选择 CUDA、CPU 或自动回退；
- 接收预处理后的 NCHW 张量；
- 执行 ONNX 图并返回原始输出张量；
- 提供模型输入输出元数据，用于模型包启动校验。

### 推理前后处理

```text
BGR 视频帧
  → 调整尺寸/letterbox
  → BGR 或 RGB 通道顺序
  → scale、mean、std 归一化
  → NCHW float 张量
  → ONNX Runtime 推理
  → 原始输出张量
  → YOLOX/YOLOS/YOLO26 解码
  → Detection(Label, Confidence, Bounds)
```

ONNX Runtime 只返回模型输出张量；是否能直接看到标签名取决于使用的上层封装。本项目直接使用 ONNX Runtime，因此由项目解码器结合 `labels.txt` 将类别编号转换为标签名称。

### 执行设备设置

- `Auto`：优先尝试 CUDA，不可用时按配置回退 CPU；
- `Cuda`：请求 CUDA 执行提供程序；
- `Cpu`：只使用 CPU；
- `AllowCpuFallback`：控制 CUDA 初始化失败时是否允许降级。

### 不负责什么

ONNX Runtime 不负责视频读取、目标跟踪、持续时间判断或报警入库。

## 7. YOLO 解码器

### 职责

解码器是模型原始输出与统一业务检测结果之间的适配层：

- 读取模型输出行和列；
- 计算目标置信度和类别置信度；
- 将类别编号映射到 `labels.txt`；
- 将模型输入空间的框还原到原始画面；
- 对需要的模型执行 NMS，移除大量重叠候选框；
- 输出统一的 `Detection`。

### 当前支持

| Decoder | 典型输出 | 处理方式 |
|---|---|---|
| `YOLOX` | 多尺度网格候选 | stride 解码、置信度过滤、NMS |
| `YOLOS` | 检测查询结果 | 类别与边界框解释、过滤、NMS |
| `YOLO26` | 已整理的检测行 | 读取框、分数和类别，按阈值过滤 |

模型使用哪个解码器，由各模型目录中的 `manifest.json` 指定，不应根据文件扩展名猜测。

## 8. SQLite 与 Microsoft.Data.Sqlite

### 职责

- 创建和迁移本地数据库；
- 保存视频源、区域和策略配置快照；
- 保存报警开始时间、结束时间、最大置信度和模型/策略快照；
- 保存截图相对路径和人工处置状态；
- 支持报警历史筛选、分页和保留期删除。

### 设计特点

- 单机数据库，无需单独安装数据库服务；
- 使用参数化 SQL；
- 多语句结构变更使用事务；
- 启用外键；
- 初次建库启用 WAL，提高桌面端读写并发；
- 路径从 `AppContext.BaseDirectory` 解析，不依赖 Visual Studio 当前目录。

### 数据边界

SQLite 保存业务记录和文件相对路径，实际图片内容由 `SnapshotStore` 写入磁盘。删除历史数据时，`RetentionService` 协调数据库记录与截图文件。

## 9. NLog

### 职责

- 记录应用启动失败；
- 记录有助于定位的运行异常；
- 将日志写入配置指定的本地文件；
- 对日志消息中的 RTSP 用户名、密码等敏感字段进行处理。

`NLog.config` 随程序复制到输出目录，应用启动时从 `AppContext.BaseDirectory` 显式加载。

### 不负责什么

NLog 不代替界面运行状态。视频、推理、数据库和存储健康状态仍通过 `RuntimeHealth` 显示给用户。

## 10. xUnit、Test SDK 与 Coverlet

### 职责

- xUnit：定义和执行事实测试、参数化测试；
- Microsoft.NET.Test.Sdk：让 `dotnet test` 和 Visual Studio 发现测试；
- xunit.runner.visualstudio：Visual Studio 测试窗口适配；
- Coverlet：采集 Core 和 Infrastructure 的覆盖率数据。

### 测试分层

- Core 测试主要是快速、无外部资源的纯逻辑测试；
- Infrastructure 测试使用可注入视频会话、合成 ONNX、临时 SQLite 和临时目录；
- App 测试重点验证 ViewModel、配置保存、UI 坐标转换和组合根；
- RTSP、真实 USB 摄像头和 CUDA 硬件仍需要部署机器上的实机验证。

## 11. 项目自编代码与第三方依赖的边界

| 能力 | 第三方依赖提供 | 项目自己实现 |
|---|---|---|
| 视频接入 | OpenCV/FFmpeg/Windows 后端 | 输入选择、重连、状态、容量 1 缓冲、资源释放 |
| 模型推理 | ONNX Runtime | 模型包校验、预处理、解码、标签映射、设备回退状态 |
| 行为识别 | 模型提供基础目标框 | 人与手机/头部/安全帽关联、可切换策略 |
| 报警 | 无通用业务实现 | 持续时间、漏检容忍、冷却和报警生命周期 |
| 数据库 | SQLite 引擎和驱动 | 表结构、迁移、查询、事务和业务映射 |
| UI | WPF 控件系统 | 工业主题、三个页面、检测覆盖层和交互流程 |
| MVVM | Toolkit 代码生成 | 页面状态、命令内容和生命周期协调 |

这一区分很重要：模型和依赖提供底层能力，但“什么情况算违规、何时报警、如何保存证据”均由项目代码控制。

## 12. 技术选型的整体关系

```mermaid
flowchart TB
    WPF["WPF + MVVM<br/>交互与展示"] --> Controller["PipelineController<br/>UI/运行适配"]
    Controller --> OpenCV["OpenCvSharp<br/>视频解码"]
    Controller --> Pipeline["DetectionPipeline<br/>流程编排"]
    Pipeline --> ORT["ONNX Runtime<br/>模型执行"]
    Pipeline --> Domain["Core<br/>跟踪、关联、策略、状态机"]
    Pipeline --> SQLite["Microsoft.Data.Sqlite<br/>报警记录"]
    Pipeline --> Files["SnapshotStore<br/>图片证据"]
    App["AppBootstrapper"] --> WPF
    App --> Controller
    NLog["NLog"] -.运行日志.-> App
    NLog -.运行日志.-> Pipeline
```

当前技术栈适合单机、单路、离线推理的工业桌面场景：部署简单、无需服务器，并且业务判断可以独立于具体模型持续迭代。
