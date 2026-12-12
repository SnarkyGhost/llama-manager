# llama-manager

**作者：SnarkyGhost**

`llama-manager` 是一个面向本地大模型玩家的 `llama.cpp / llama-server` GUI 图形化管理与参数调优工具。

本人是本地大模型与 `llama.cpp` 爱好者，开发这个工具，是为了给 `llama-server` 的参数提供一个真正人机友好的管理界面：不用每天翻 `--help`、不用手写 INI，也能把 Dense / MOE、投机解码、显存卸载、上下文、采样和调试参数系统地管起来。

本项目基于 **llama.cpp 1.1.1-dev（build 13046，commit 90cbf22e9）** 开发，随包运行时以该版本为准。

> 当前项目主要由作者一人维护。欢迎 Issue、PR、参数查证、真实硬件测试和使用反馈。

**官方 GitHub：** <https://github.com/SnarkyGhost/llama-manager>

---

## 关键词与适用场景

```text
llama.cpp / llama-server / GGUF
QwenPaw-Flash-9B / Qwen3.5-9B
Qwen4-35B-A3B / MOE / Dense
无限制版 / 消融版
MTP / Draft / N-gram / 投机解码
VRAM / RAM / GPU / token/s
Windows 图形化管理 / 参数调优
```

如果你正在找：

- 一个不用手写 INI 的 `llama-server` 管理器
- 能把 llama.cpp 参数解释清楚的桌面工具
- Qwen 系列 Dense / MOE 模型的部署与调参入口
- 能实际观察 VRAM、RAM、GPU 和 token/s 的本地工具

这个项目就是为你准备的。

---

## 项目定位

```text
本地 llama.cpp 模型的图形化管理
+ 参数解释与校验
+ Dense / MOE 部署
+ 沙盒调参 Profile
+ 实时性能观测
+ 调试与原始 preset 入口
```

不是“自动替用户调参”的工具，也不是“保证所有模型开箱最快”的工具。

原则：

- 不内置推荐参数值
- 不根据硬件自动填参
- 不自动选择“最优配置”
- 每个参数尽量提供说明、用法、取值范围和依赖关系
- 参数最终由用户决定

---

## 主要功能

### 模型与参数管理

- `llama-server` router 模式
- 多模型管理：加载、卸载、停用、别名、热切换
- 全局默认 + 模型级覆写
- 参数留空继承
- 上下文、GPU 层数、batch / ubatch、threads、KV 精度、Flash Attention
- 多 GPU：split-mode、tensor-split、main-gpu、device
- 内存与映射：load-mode、no-kv-offload、numa、n-cpu-ffn
- RoPE / YaRN
- 采样参数：seed、top-k、top-p、min-p、repeat / presence / frequency penalty
- chat template、reasoning 开关、输出格式、思考预算
- 原始 preset 专家参数，按当前 `llama-server --help` 校验

### Dense / MOE 双路径

- GGUF 自动识别 DENSE / MOE
- 主模型 MOE：`cpu-moe`、`n-cpu-moe`、MoE cache、cache CPU share
- Draft MOE 独立探测与显隐
- DENSE 模型自动跳过不适用的 MOE 参数
- 已验证 QwenPaw-Flash-9B、Qwen3.5-9B 等 Dense 路径
- 兼容 Qwen4-35B-A3B 等 MOE 模型的参数配置与部署

### 投机解码

- MTP 内嵌 / 外挂
- DFlash / DFlash2
- DSpark
- LiliCorr
- EAGLE3
- 简单草稿
- N-gram：simple / map-k / map-k4v / mod / cache
- Draft 长度、概率阈值、设备、线程、ubatch、Draft MOE

### 沙盒调参

- 按模型 alias 保存 Profile
- 参数快照、复制、覆盖、删除、导入、导出
- active / deactive 临时隔离
- active 参数不写 dashboard
- active 时模型页仍可继续调参
- 先停服务、再解除 active，避免配置与运行状态不一致
- 崩溃恢复与原子写入备份

### 调试与监控

- 参数预览与逐行解释
- 原始 preset 编辑
- 调试启动窗口
- 实时监控 VRAM、RAM、GPU 使用率
- 生成速度、prefill / decode、token/s
- 服务状态、模型状态、错误日志入口

---

## 目录结构

> **请严格按照下面的目录结构建立目录。**  
> 程序按程序根目录的相对路径查找 `config`、`models`、`deps/llama.cpp`，  
> 目录层级不对时，即使文件存在也可能无法加载。  
> 发布包解压后，请不要随意移动 `LlamaManager.exe`、`config`、`models`、`deps` 的相对位置。

```text
llama-manager/
├─ src/                      源代码与资源
├─ config/                   配置文件
│  ├─ dashboard.json         当前运行配置
│  └─ default.json           默认配置
├─ models/                   GGUF 模型目录
├─ deps/
│  └─ llama.cpp/             llama.cpp 运行时（自行下载）
├─ runtime/                  运行库下载说明
├─ release/                  发布包
├─ LlamaManager.exe          主程序
├─ LlamaManager.dll
└─ 其他运行文件
```

配置、模型、运行时均使用程序目录下的相对路径，方便整个目录搬移。  
**目录结构本身就是程序约定的一部分。**

---

## 快速开始

1. 解压发布包。
2. 从官方 llama.cpp Releases 下载运行时，按 `deps/llama.cpp/README.MD` 放入 `deps/llama.cpp/`。
3. 将 GGUF 模型放入 `models/` 对应子目录。
4. 启动 `LlamaManager.exe`。
5. 在设置页指定模型路径、上下文、GPU 层数等参数。
6. 保存后启动服务。
7. 在模型页按需配置 Dense / MOE、投机解码和高级参数。

`release` 中的单文件版本通常不需要额外安装 .NET Runtime。  
如果使用源码构建或框架依赖版本，请参考 `runtime/README.MD`。

---

## 发布包内容

Release 包只包含：

```text
LlamaManager.exe
config/
deps/llama.cpp/README.MD
models/README.MD
```

不再内置 `llama.cpp` 二进制、模型文件和运行库安装包。

请按说明自行从官方下载：

- llama.cpp：`deps/llama.cpp/README.MD`
- 模型：`models/README.MD`

这样主包保持较小，用户也能选择适合自己的 CPU / CUDA / Vulkan / ROCm 运行时。

---

## 内置部署方案：下载即可用

`config/dashboard.json` 和 `config/default.json` 已内置两套可直接参考的模型条目：

```text
QwenPaw-Flash-9B
  → 主打部署方案
  → 下载模型后放到 models\QwenPaw\ 对应位置即可加载
  → 作者本机实测 80+ token/s

Qwen3.5-9B
  → 对照组模型
  → 用于对比不同模型、量化和投机解码配置
```

也就是说，**下载管理器本身就附带一套可用的部署方案**：

1. 下载本项目
2. 从作者网盘下载 QwenPaw-Flash-9B
3. 按配置中的相对路径放入 `models/`
4. 启动服务即可

80+ token/s 是作者本机环境下的实测结果：

```text
CPU：13900HX
内存：DDR5 32GB 4800MHz
GPU：RTX 4080 Laptop 12GB
```

实际速度会受模型量化、上下文长度、batch / ubatch、GPU 驱动、显存占用和采样参数影响，不构成对所有硬件的性能承诺。

> 作者网盘中的模型均为 **无限制版 / 消融版**。

---

## 模型资源

作者整理的模型资源（夸克网盘）：

```text
链接：https://pan.quark.cn/s/8932ed43ab8e?pwd=rH1v
```

资源包含 **无限制版 / 消融版** 模型。  
请自行确认模型许可、来源和本地法律法规，模型行为与输出由模型自身及使用者负责。

更多说明见 `models/README.MD`。

---

## 作者硬件

```text
CPU：13900HX
内存：DDR5 32GB 4800MHz
GPU：RTX 4080 Laptop 12GB
```

当前配置用于开发、调参和真实模型验证；不同硬件上的性能表现会有差异。

---

## 当前维护状态

- 作者一人维护
- 欢迎提交 Issue、PR、参数资料、测试结果和使用反馈
- 代码、参数注册表、Dense / MOE 路径、Profile / active 状态均有持续整理
- 文档与功能会随版本继续补充

“独木难成林。”  
这个项目目前靠一个人维护，但本地模型生态需要更多人一起测试、查证和开发。  
无论你是会 C#、熟悉 llama.cpp、能测试模型，还是只愿意提一个 Issue，都欢迎加入。

“互联网的精神是开放和共享。”  
本项目会坚持免费开源，也希望通过开放协作，为社区提供更多可用的本地模型工具。

---

## 联系方式

```text
QQ：1137687937
微信：18063260619
抖音：SnarkyGhost
B站：快乐小狗杠杠
```

---

## 贡献

欢迎加入维护。提交前请先阅读：

- `CONTRIBUTING.MD`
- `docs/ARCHITECTURE.MD`
- `docs/PARAMETERS.MD`
- `docs/TROUBLESHOOTING.MD`

新增参数时，优先保证：

1. 参数有解释和取值范围
2. UI 与 preset 行为一致
3. 不适用参数不写入 preset
4. 不破坏已有配置和 Profile
5. Release 构建和现有回归通过

---

## 已知限制

- 主要面向 Windows / WPF 桌面环境
- 不内置模型和 llama.cpp 二进制
- 不提供自动最优参数推荐
- 不承诺所有模型、所有量化和所有硬件组合都能达到最佳性能
- llama.cpp 的 MOE cache 大小固定，运行中不会自动增长
- 单文件发布包不包含模型；模型需自行准备

---

## 永久免费开源声明

本项目永久免费开源，采用 MIT License。

不提供付费闭源版本，不通过本项目收取软件使用费。  
欢迎学习和二次开发，但请保留原作者信息与许可证声明。

模型、llama.cpp 及其他第三方组件遵循各自许可证，本项目不替代其授权。

---

## 免责声明

本项目按“现状”提供，不附带任何明示或暗示担保。

使用本项目加载模型、修改参数、运行服务所产生的输出、性能、数据损失或合规风险，由使用者自行承担。

请遵守模型许可证、当地法律法规和平台使用规则。
