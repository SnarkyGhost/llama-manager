# 更新记录

## v1.0.0

首个正式发布版本。

### 模型与参数

- llama-server router 多模型管理
- 全局默认 + 模型级覆写
- Dense 参数路径
- MOE 主模型参数与 Draft MOE
- MTP / DFlash / DFlash2 / DSpark / LiliCorr / EAGLE3 / 简单草稿
- N-gram 多种路径
- 原始 preset 与参数逐行解释
- 参数搜索、tooltip、分组折叠

### 沙盒调参

- 按模型 alias 的 Profile 页面
- Profile 保存、覆盖、复制、删除、导入、导出
- active / deactive 隔离
- active 时模型页继续调参
- 崩溃恢复
- 原子写入、备份与 schemaVersion

### 服务与监控

- 服务启动、停止、重启
- 模型加载、卸载、停用
- VRAM / RAM / GPU / token 速度监控
- 调试启动窗口
- 托盘与主题
- alias 完整性校验
- active 先停服务再解除

### 发布

- 单文件自包含 Windows x64 发布包
- 内置 llama.cpp 运行时目录约定
- 配置、模型、运行时相对路径

### 已知限制

- 仅 Windows
- 不包含模型
- 不提供自动最优参数
- MOE cache 不支持运行时自动增长
