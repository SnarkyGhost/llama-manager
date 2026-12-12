# 贡献指南

作者：SnarkyGhost

感谢你愿意参与 `llama-manager`。

当前项目主要由作者一人维护，欢迎以下形式的贡献：

- 真实模型 / 硬件测试
- 参数说明纠错
- llama.cpp 版本兼容验证
- UI 与交互改进
- 文档修订
- Bug 复现与日志
- 代码 PR

## 提交 Issue 前

请尽量提供：

```text
llama-manager 版本
Windows 版本
llama.cpp 版本
模型名称 / 量化
GPU / 显存 / 内存
复现步骤
预期结果
实际结果
日志或截图
```

不要提交包含 API Key、私人路径或模型授权信息的截图。

## 代码约定

- 中文界面，简体中文提示
- 不内置推荐参数
- 不自动替用户选择最优配置
- 参数说明与 preset 行为保持一致
- 新增参数必须考虑继承、清空和不适用场景
- 配置/Profile 修改要考虑旧数据迁移

## 构建

需要：

```text
Windows
.NET 10 SDK
```

命令：

```bat
dotnet build src\LlamaManager.csproj -c Release
```

编译产物输出到项目根目录。

## 提交 PR 前

至少完成：

1. Release 构建
2. 启动程序
3. 设置页参数保存/重载
4. 模型页参数保存
5. Profile 应用/解除
6. 不适用参数不写 preset

涉及 MOE / Draft / 参数结构时，请说明使用的模型和草稿类型。

## 文档

- 根目录：`README.MD`
- 架构：`docs/ARCHITECTURE.MD`
- 参数：`docs/PARAMETERS.MD`
- 排障：`docs/TROUBLESHOOTING.MD`
- 运行时：`runtime/README.MD`
- 模型资源：`models/README.MD`

## 交流

```text
QQ：1137687937
微信：18063260619
抖音：SnarkyGhost
B站：快乐小狗杠杠
```

请保持友善、就事论事。  
项目永久免费开源，不接受以付费闭源为条件的“合作”。
