# 运行时安装包

本目录只提供官方下载入口，不随仓库分发安装包。

## Visual C++ 运行库

`llama.cpp` 的 Windows 原生运行库可能依赖 Microsoft Visual C++ Redistributable。

官方下载：

- 说明页：<https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist>
- x64 安装包：<https://aka.ms/vs/17/release/vc_redist.x64.exe>

## .NET Desktop Runtime

源码构建或框架依赖版本需要 .NET Desktop Runtime。

官方下载：

- .NET 10 下载页：<https://dotnet.microsoft.com/download/dotnet/10.0>
- Desktop Runtime 请选择 **Windows x64** 的 `.NET Desktop Runtime`

说明：

- 根目录发布包是 **单文件自包含版本**，通常不需要额外安装 .NET Runtime。
- 如果使用框架依赖构建、自行编译源码，或运行环境提示缺少 .NET，请安装对应版本的 .NET Desktop Runtime。
- 安装包版本应与程序目标框架一致，本项目目标框架为 `net10.0-windows`。

请只使用 Microsoft 官方下载地址。
