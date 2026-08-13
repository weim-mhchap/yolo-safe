# YOLO Safe 项目结构说明

本文档基于当前 `YoloSafe.sln` 源代码整理，用于帮助开发人员快速理解项目边界、依赖关系、运行链路以及功能扩展位置。

## 1. 项目目标

YOLO Safe 是一个运行在 Windows 上的单路视频安全监控程序，当前支持：

- RTSP、USB 摄像头和本地视频文件接入；
- 行人、手机、安全帽相关 ONNX 模型推理；
- 行人跟踪、目标关联、持续时间和漏检容忍判断；
- 实时画面、检测框、运行指标和报警信息展示；
- 报警截图、SQLite 历史记录、人工处置和定期清理；
- CPU、CUDA 以及 CUDA 失败后的 CPU 回退；
- 系统配置保存、USB 摄像头识别和实时画面左右镜像。

## 2. 解决方案组成

```text
YoloSafe.sln
├─ src/
│  ├─ YoloSafe.Core/                 领域规则与纯业务逻辑
│  ├─ YoloSafe.Infrastructure/       视频、推理、数据库、截图和运行流水线
│  └─ YoloSafe.App/                  WPF 界面、MVVM、配置和对象组装
├─ tests/
│  ├─ YoloSafe.Core.Tests/           领域规则测试
│  ├─ YoloSafe.Infrastructure.Tests/ 基础设施及流水线测试
│  └─ YoloSafe.App.Tests/            ViewModel、配置、转换器和启动测试
├─ Models/
│  ├─ PersonPhone/                   行人/手机模型包
│  └─ SafetyHelmet/                  安全帽模型包
├─ docs/                             设计、模型来源和项目文档
├─ Directory.Build.props             全局 .NET、Windows、x64 编译设置
└─ Directory.Packages.props          NuGet 版本集中管理
```

三个生产项目的依赖方向如下：

```mermaid
flowchart LR
    App["YoloSafe.App<br/>界面与组合根"] --> Infrastructure["YoloSafe.Infrastructure<br/>外部能力与运行流水线"]
    App --> Core["YoloSafe.Core<br/>领域规则"]
    Infrastructure --> Core
```

关键原则：

- `Core` 不引用 WPF、OpenCV、ONNX Runtime 或 SQLite；
- `Infrastructure` 实现 `Core` 定义的抽象，并处理外部资源；
- `App` 在启动时选择具体实现并把它们组装成可运行程序；
- 测试项目按生产项目边界组织，避免所有测试堆在一个工程中。

## 3. YoloSafe.Core

`YoloSafe.Core` 是业务规则中心。它只处理标准化坐标、检测结果、行为证据、目标跟踪和报警状态，不关心视频来自哪个协议，也不直接操作数据库。

### 3.1 目录职责

| 目录 | 职责 | 主要内容 |
|---|---|---|
| `Abstractions` | 定义可替换边界 | 检测模型、跟踪器、行为策略、报警仓储、配置仓储、时钟接口 |
| `Configuration` | 运行规则和持久化配置的数据结构 | 推理设备、阈值、策略持续时间、漏检容忍、冷却时间 |
| `Geometry` | 分辨率无关的几何计算 | 归一化点、矩形、多边形、区域包含判断 |
| `Models` | 领域数据 | 检测结果、跟踪行人、行为证据、报警事件、查询条件 |
| `Services` | 通用业务算法 | IOU 跟踪、检测目标关联、报警状态机 |
| `Strategies` | 可切换判断标准 | 手机接近策略、安全帽头部覆盖策略、禁用策略 |

### 3.2 当前判断逻辑

手机行为由 `ProximityStrategy` 判断：

1. 行人中心必须位于启用的检测区域；
2. 手机检测置信度必须达到策略阈值；
3. `DetectionAssociator` 将手机框与当前跟踪行人进行关联；
4. 关联明确时产生 `Candidate`，否则产生 `Clear`。

安全帽行为由 `HeadCoverageStrategy` 判断：

1. 行人中心必须位于检测区域；
2. 必须取得唯一、可靠的头部关联；
3. 若头部关联不可靠或存在歧义，返回 `Unknown`，不直接报警；
4. 可靠头部没有匹配安全帽时产生 `Candidate`；
5. 匹配到安全帽时产生 `Clear`。

`AlarmStateMachine` 再将逐帧证据转换为业务报警：

```text
正常 → 候选 → 达到持续时间 → 报警中
候选/报警中 → 短时漏检 → 继续保持
报警中 → 超过漏检容忍 → 报警结束并进入冷却
冷却结束 → 允许产生下一次报警
```

因此，单帧模型结果不等于最终报警；模型结果必须经过目标关联、策略判断和时间状态机。

## 4. YoloSafe.Infrastructure

`YoloSafe.Infrastructure` 连接程序与外部世界，负责实际视频读取、ONNX 推理、数据存储、报警证据和整条检测流水线。

### 4.1 目录职责

| 目录 | 职责 | 主要内容 |
|---|---|---|
| `Video` | 视频输入与帧生命周期 | RTSP、USB、文件读取，摄像头枚举，重连，最新帧缓冲 |
| `Inference` | 固定模型加载和推理 | 模型清单校验、张量预处理、执行设备选择、YOLO 解码 |
| `Inference/Decoders` | 解释不同 ONNX 输出格式 | `YOLOX`、`YOLOS`、`YOLO26` 输出转换为统一 `Detection` |
| `Pipeline` | 串联每帧业务流程 | 双模型顺序推理、跟踪、策略、状态机、截图、入库、指标 |
| `Persistence` | SQLite 数据访问 | 建库迁移、报警查询/写入、配置写入 |
| `Storage` | 文件证据和保留策略 | 原图/推理图保存、历史数据与文件清理 |
| `Alerts` | 报警输出 | 声音报警及无声实现边界 |
| `Paths` | 数据路径解析 | 将相对数据库路径解析到程序目录 |

### 4.2 视频输入

`VideoSourceFactory` 根据系统配置创建一种 `OpenCvVideoSource`：

- RTSP：使用 FFmpeg 后端，并在断流或读取异常后重连；
- USB：使用 Windows 摄像头设备序号，支持摄像头友好名称枚举；
- File：读取本地文件，播放完成后正常结束，不循环重连。

视频源内部使用容量为 1 的 `LatestFrameBuffer`。当生产速度高于消费速度时，旧帧会被丢弃，只保留最新帧，防止实时系统因为积压而越来越延迟。

### 4.3 ONNX 模型目录

```text
Models/
├─ PersonPhone/
│  ├─ model.onnx
│  ├─ labels.txt
│  ├─ manifest.json
│  └─ LICENSE.txt
└─ SafetyHelmet/
   ├─ model.onnx
   ├─ labels.txt
   ├─ manifest.json
   └─ LICENSE.txt
```

`FixedModelLoader` 在创建推理会话前校验用途、文件、SHA-256、标签、输入输出名称和维度。`OnnxDetectionModel` 根据 `manifest.json` 选择解码器，将模型原始张量输出统一转换为：

```text
标签 + 置信度 + 归一化边界框
```

如果双模型缺失或校验失败，程序仍允许视频预览，但检测和报警降级为不可用状态。

### 4.4 检测流水线

一次视频帧的主流程如下：

```mermaid
flowchart LR
    Source["RTSP / USB / 文件"] --> OpenCV["OpenCV 解码 BGR 帧"]
    OpenCV --> Buffer["容量 1 最新帧缓冲"]
    Buffer --> Preview["实时预览事件"]
    Buffer --> Preprocess["尺寸缩放与张量预处理"]
    Preprocess --> Phone["PersonPhone ONNX"]
    Phone --> Helmet["SafetyHelmet ONNX"]
    Helmet --> Decode["YOLO 解码与阈值过滤"]
    Decode --> Track["IOU 行人跟踪"]
    Track --> Associate["手机/头部/安全帽关联"]
    Associate --> Strategy["可切换行为策略"]
    Strategy --> State["持续时间/漏检/冷却状态机"]
    State --> Overlay["实时检测框与状态"]
    State --> Alarm["截图 + SQLite + 声音报警"]
```

`DetectionPipeline` 拥有这条链路的运行和释放责任。连接时创建一条新流水线，断开时停止视频读取、取消任务并释放视频与 ONNX 资源。

## 5. YoloSafe.App

`YoloSafe.App` 是 WPF 桌面端，负责程序启动、依赖组装、页面状态、用户操作和视觉呈现。

### 5.1 目录职责

| 目录/文件 | 职责 |
|---|---|
| `App.xaml(.cs)` | 应用入口、日志初始化、启动失败处理、程序重启 |
| `Bootstrap` | 读取配置、迁移数据库、加载模型、创建流水线和 ViewModel |
| `ViewModels` | 实时监控、历史查询、系统设置、区域编辑和页面导航 |
| `Views` | 主窗口、截图预览窗口、统一样式消息框 |
| `Services` | UI 与检测流水线之间的事件适配、生命周期和定时清理 |
| `Models` | 只服务于页面展示的数据结构 |
| `Converters` | 归一化坐标、镜像坐标、可见性转换 |
| `Controls` | ComboBox 交互辅助行为 |
| `Themes` | 深色工业界面的颜色和控件样式 |
| `Assets` | 程序图标等静态资源 |
| `appsettings.json` | 视频源、推理、策略、镜像、声音和存储配置 |
| `NLog.config` | 本地文件日志配置 |

### 5.2 页面划分

- 实时监控：视频画面、检测框、FPS、延迟、丢帧、连接状态和实时报警；
- 报警历史：条件查询、分页、截图预览、截图定位、人工确认和误报标记；
- 系统设置：视频源、USB 摄像头、推理设备、策略阈值、区域、声音、保留期和左右镜像。

### 5.3 启动流程

```mermaid
sequenceDiagram
    participant App
    participant Bootstrapper
    participant SQLite
    participant Models
    participant UI

    App->>Bootstrapper: InitializeAsync
    Bootstrapper->>Bootstrapper: 读取 appsettings.json
    Bootstrapper->>SQLite: 建库并执行迁移
    Bootstrapper->>SQLite: 保存当前运行配置
    Bootstrapper->>Models: 校验两个固定模型包
    Bootstrapper->>Bootstrapper: 创建流水线控制器与保留任务
    Bootstrapper->>UI: 创建 MainViewModel
    App->>UI: 设置 DataContext 并显示 MainWindow
```

### 5.4 配置生效方式

系统设置保存到程序输出目录旁的 `appsettings.json`。当前设置页面会提示重启，重启后 `AppBootstrapper` 重新读取配置并创建新运行对象。

左右镜像只影响实时展示：视频图像水平翻转，检测框横坐标按 `1 - Left - Width` 计算，框内文字保持正常方向；模型输入、判断结果和证据原图不因显示镜像而改变。

## 6. 数据与文件

默认运行数据位于程序目录下：

```text
Data/
├─ yolo-safe.db          SQLite 数据库
└─ Snapshots/
   └─ yyyy/MM/dd/         报警原图与 `.inference.jpg` 推理标注图
```

SQLite 当前包含：

| 表 | 作用 |
|---|---|
| `SchemaVersions` | 数据库结构版本 |
| `VideoSources` | 视频源配置快照 |
| `DetectionZones` | 检测区域 |
| `StrategyProfiles` | 行为策略配置 |
| `ModelPackages` | 模型包信息结构 |
| `AlarmEvents` | 报警起止、置信度、证据和人工处置 |
| `ConfigurationChanges` | 配置变更审计结构 |

数据库启用 WAL 模式，并为报警时间、来源、类型和处置状态建立索引。

## 7. 测试结构

| 测试项目 | 主要验证内容 |
|---|---|
| `YoloSafe.Core.Tests` | 几何、关联、跟踪、策略和报警状态机 |
| `YoloSafe.Infrastructure.Tests` | 视频重连、最新帧、模型校验、预处理、解码、SQLite、截图、清理和完整流水线 |
| `YoloSafe.App.Tests` | 启动组合、ViewModel、设置保存、历史分页、UI 坐标转换和退出顺序 |

常用验证命令：

```powershell
dotnet restore .\YoloSafe.sln
dotnet test .\YoloSafe.sln -c Release --no-restore
dotnet build .\YoloSafe.sln -c Release --no-restore
```

## 8. 功能扩展位置

| 需求 | 优先修改位置 |
|---|---|
| 新增视频协议或输入方式 | `Infrastructure/Video`，实现或扩展 `IVideoSource` |
| 更换模型输入输出契约 | 模型 `manifest.json`、`Inference` 预处理与解码器 |
| 新增 YOLO 输出格式 | `Infrastructure/Inference/Decoders`，再由 `OnnxDetectionModel` 选择 |
| 新增行为判断标准 | `Core/Strategies` 实现 `IBehaviorStrategy`，在组合根注册 |
| 调整持续时间/漏检/冷却 | `StrategyProfile`、`AlarmStateMachine` 和系统配置 |
| 新增报警输出方式 | 实现 `IAlarmSink`，在 `AppBootstrapper` 选择实现 |
| 新增数据库查询或字段 | `SchemaMigrator`、仓储接口和仓储实现 |
| 新增页面 | `App/Views`、`App/ViewModels`，由 `MainViewModel` 导航 |
| 修改界面主题 | `App/Themes/DarkTheme.xaml` |

扩展时应继续保持依赖方向：纯判断规则放入 `Core`，外部设备和存储实现放入 `Infrastructure`，界面与实例选择放入 `App`。
