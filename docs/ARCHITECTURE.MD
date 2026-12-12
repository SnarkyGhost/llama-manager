# 架构说明

作者：SnarkyGhost

## 1. 总体结构

```text
WPF UI
  ├─ 设置页
  ├─ 模型页
  ├─ Profile / 沙盒调参
  ├─ 监控页
  └─ 调试 / 接入窗口
        │
        ▼
服务层
  ├─ ConfigService
  ├─ RouterService
  ├─ ParameterCatalog
  ├─ ParameterPresetBuilder
  ├─ ParameterProfileStore
  ├─ ActiveProfileStore
  ├─ GgufInspector
  └─ MonitorService / GpuMonitor
        │
        ▼
llama-server（router 模式）
  └─ config/models.ini
```

程序本身不实现推理，负责配置、启动、管理和观测 `llama-server`。

## 2. 配置状态

### dashboard

```text
config/dashboard.json
```

当前生效的 deactive 配置。

### default

```text
config/default.json
```

“恢复默认”使用的默认配置，与 dashboard 分离。

### Profile

```text
config/profiles/<ModelId>.json
```

一个模型对应一个 Profile 页面，保存该模型的多组参数快照。

### active

```text
config/active-profiles.json
```

临时 active 覆盖层的恢复快照。

## 3. active / deactive

核心规则：

```text
dashboard = deactive 配置
active = 临时模型级覆盖层
active 参数不写 dashboard
解除 active 后恢复 deactive
```

应用 active 时：

1. 将 Profile 参数写入模型内存覆盖层
2. 写入 active-profiles.json
3. 停止当前服务
4. 重写 preset
5. 用户重新启动服务

解除 active 时：

1. 先停止服务
2. 确认停止成功
3. 清除模型 active 参数
4. 删除 active 快照
5. 重写 deactive preset

## 4. 参数链路

新增参数通常需要经过：

```text
ParameterCatalog
  → ParameterPresetBuilder
  → AppConfig / ModelProfile
  → ModelEditWindow
  → 校验
  → preset 输出
```

`ParameterCatalog` 负责参数键、preset 键、说明、作用域和来源。  
`ParameterPresetBuilder` 负责模型 preset 的取值和写入条件。  
`ModelEditWindow` 负责控件、跨字段校验和保存。

## 5. preset 生成

`RouterService.BuildModelSection()` 负责：

- 模型头
- active 原始参数
- 标准参数
- 原始 preset
- 投机解码参数

`config/models.ini` 由程序重写，不建议手工长期维护。

## 6. 文件安全

- 配置和 Profile 使用原子写入
- 写入前保留 `.bak`
- 损坏文件保留 `.corrupt-*`
- schemaVersion 用于未来格式迁移

## 7. 约束

- 不自动生成“最佳参数”
- 不根据 GPU 自动决定 MOE 分层
- 不把不适用参数写入 preset
- 不因新手可能不懂而删除稳定参数入口

项目优先保证：

```text
可解释
可回滚
可复现
```

而不是“自动变快”。
