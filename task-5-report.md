# Task 5 交付报告：SQLite、配置、报警历史与审计

## 实现范围

- 新增从 `AppContext.BaseDirectory` 解析相对数据库路径的 `AppPaths`；`SqliteDatabase` 在打开每个连接时启用外键，并仅在首次建库迁移时启用 WAL。
- 新增幂等的 v1 迁移：`SchemaVersions` 以及六个业务表 `VideoSources`、`DetectionZones`、`StrategyProfiles`、`ModelPackages`、`AlarmEvents`、`ConfigurationChanges`；报警表有触发时间、来源、类型、处置状态索引，模型表以部分唯一索引保证每个用途仅一个激活模型。
- 新增不依赖 `Microsoft.Data.Sqlite` 的 Core 仓储契约、报警过滤条件和配置 DTO；SQLite 映射及 SQL 保留在 Infrastructure。
- 新增参数化、取消友好的报警仓储和配置仓储。报警查询与计数共享同一过滤构造逻辑，使用数据库 `LIMIT/OFFSET` 分页；处置更新与审计写入位于同一显式事务。
- 检测区域只接受包含至少三个 `[0..1, 0..1]` 点的 JSON；敏感审计值持久化为 `***CHANGED***`。

## TDD 证据

先创建 `YoloSafe.Infrastructure.Tests` 的真实临时 SQLite 集成测试并运行：当时由于 `Persistence`、`Paths` 和 Core 配置 DTO 尚不存在，编译按预期失败。实现后运行的聚焦持久化测试通过 6/6，覆盖：

- 首次/重复迁移、WAL、每连接外键；
- `SearchAsync` 和 `CountAsync` 过滤一致性、页边界；
- 处置更新与操作员审计；
- 每用途单一激活模型；
- 归一化区域 JSON 与敏感审计脱敏。

## 最终验证

| 命令 | 结果 |
| --- | --- |
| `dotnet test .\\tests\\YoloSafe.Infrastructure.Tests\\YoloSafe.Infrastructure.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~Persistence"` | 6/6 通过 |
| `dotnet test .\\tests\\YoloSafe.Core.Tests\\YoloSafe.Core.Tests.csproj -c Release --no-restore` | 36/36 通过 |
| `dotnet test .\\YoloSafe.sln -c Release --no-restore` | 42/42 通过 |
| `dotnet build .\\YoloSafe.sln -c Release --no-restore` | 0 警告，0 错误 |

## 已知边界

- 当前任务只提供持久化边界；应用启动组合（迁移后构建仓储）和 DPAPI 密钥保护将由后续任务接入。
- 测试临时 WAL 数据库在清理时显式清空 SQLite 连接池，避免 Windows 保留 `-wal`/主数据库句柄。
