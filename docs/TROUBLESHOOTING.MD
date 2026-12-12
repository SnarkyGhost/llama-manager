# 故障排查

作者：SnarkyGhost

## 服务无法启动

检查：

1. `deps\llama.cpp\llama-server.exe` 是否存在
2. 设置页的 llama-server 路径是否正确
3. 模型路径是否存在
4. 端口是否被占用
5. 是否有重复 alias
6. 日志中的 llama-server 错误

## 模型列表显示路径失效

发布包不内置模型。  
请把 GGUF 文件放到 `models` 对应路径，或在模型页重新选择。

配置中的路径应为相对路径：

```text
models\...
deps\llama.cpp\llama-server.exe
```

## 提示缺少运行库

- `llama.cpp` 可能需要 VC++ Redistributable
- 源码/框架依赖版本可能需要 .NET Desktop Runtime

官方链接见 `runtime/README.MD`。

## GPU 监控显示 `stdout 为空 exit=5`

这是 `nvidia-smi` 采样失败，不代表 llama-server 启动失败。  
可能原因：

- NVIDIA 驱动未安装
- `nvidia-smi` 不在 PATH
- 虚拟机/远程桌面环境中无法访问 GPU
- 驱动暂时无响应

其他监控项和模型服务通常不受影响。

## 沙盒解除失败

程序会先停服务，再解除 active。  
如果服务无法停止，active 会被保留，避免界面状态和实际运行状态不一致。

先检查：

- 是否还有 llama-server 进程
- 是否有进程占用端口
- 服务日志

## Profile 文件损坏

程序会保留 `.corrupt-*` 和 `.bak` 备份，不会静默覆盖。

可手动检查：

```text
config/profiles/<ModelId>.json
config/active-profiles.json
config/dashboard.json
```

恢复前先备份当前文件。

## 配置被保留但不自动覆盖

如果 dashboard 损坏，程序不会直接覆盖原文件，而是提示错误并保留备份。  
请先确认 `.corrupt-*` 内容，再决定恢复到哪个文件。

## 端口被占用

修改设置页端口，或结束占用端口的进程。  
修改后需要重启服务。

## API 无法访问

检查：

- Host 是否为 `127.0.0.1` 或 `0.0.0.0`
- API Key 是否一致
- 防火墙是否放行端口
- 服务是否已经完成启动

本地使用建议只监听 `127.0.0.1`。
