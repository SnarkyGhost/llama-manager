# llama.cpp 运行时

本目录用于放置 `llama.cpp` 运行时文件。

请从官方仓库下载，不要从第三方转载站获取：

- 官方仓库：<https://github.com/ggml-org/llama.cpp>
- 官方 Releases：<https://github.com/ggml-org/llama.cpp/releases>

本项目当前按以下版本开发和验证：

```text
llama.cpp 1.1.1-dev
build 13046
commit 90cbf22e9
Windows x86_64
```

下载后，将 `llama-server.exe` 及其同目录运行库放到：

```text
deps/llama.cpp/
```

目录结构示例：

```text
deps/
└─ llama.cpp/
   ├─ llama-server.exe
   └─ *.dll
```

如果找不到与当前版本完全一致的构建，优先选择同一大版本、相同后端（CPU / CUDA / Vulkan 等）的官方构建，并在设置页重新验证启动参数。

作者不在此目录分发第三方修改版运行时。
