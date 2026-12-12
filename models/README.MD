# 模型资源

模型文件体积较大，不随仓库和 Release 包内置。  
请将下载的 GGUF 文件放入本目录，并在程序设置页选择对应路径。

作者整理的模型资源（夸克网盘）：

```text
链接：https://pan.quark.cn/s/8932ed43ab8e?pwd=rH1v
```

资源包含 **无限制版 / 消融版** 模型。

推荐部署：

```text
QwenPaw-Flash-9B   主打方案，配置已内置
Qwen3.5-9B         对照组，配置已内置
```

下载后按 `config/dashboard.json` 中的相对路径放置即可。

说明：

- 请自行确认模型许可证、来源和适用范围。
- 不同量化版本对显存和速度影响很大，请根据本机硬件选择。
- 模型文件不要提交到 Git 仓库。
- 建议在 `models` 下按模型系列或量化版本建立子目录，例如：

```text
models/
├─ QwenPaw/
├─ Qwen3.5-9B/
└─ Qwen4-35B-A3B/
```

程序配置中使用相对于程序根目录的路径，例如：

```text
models\Qwen3.5-9B\模型文件.gguf
```
