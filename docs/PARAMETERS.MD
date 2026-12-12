# 参数说明

作者：SnarkyGhost

## 继承规则

参数分为：

```text
全局默认
模型级覆写
Profile 快照
active 临时覆盖
```

优先级：

```text
active
  > Profile 快照
  > 模型级覆写
  > 全局默认
```

模型级留空表示继续继承全局值，不表示“强制使用默认值”。

## 常用参数

### 模型加载

- `ctx-size`：上下文长度
- `n-gpu-layers`：GPU 卸载层数
- `batch-size`：逻辑批大小
- `ubatch-size`：物理微批大小，必须 ≤ batch
- `parallel`：并发槽位
- `kv-unified`：KV 共享池

### 线程与内存

- `threads` / `threads-batch`
- `load-mode`
- `no-kv-offload`
- `numa`
- `device`
- `n-cpu-ffn`

### GPU 切分

- `split-mode`
- `tensor-split`
- `main-gpu`

### 上下文扩展

- `rope-scaling`
- `rope-scale`
- `rope-freq-base`
- `rope-freq-scale`
- `yarn-*`

### 采样

- `seed`
- `top-k`
- `top-p`
- `min-p`
- `repeat-penalty`
- `presence-penalty`
- `frequency-penalty`

### MOE

- `cpu-moe`：所有专家留在 CPU
- `n-cpu-moe`：前 N 层专家留在 CPU
- `moe-cache-mib`：GPU 专家缓存
- `moe-cache-cpu-share`：缓存未命中时 CPU 计算比例

`cpu-moe` 与 `n-cpu-moe` 互斥。

### 投机解码

- `spec-type`
- `spec-draft-n-max`
- `spec-draft-n-min`
- `spec-draft-p-min`
- `spec-draft-p-split`
- `spec-draft-sampling`
- `spec-draft-threads`
- `spec-draft-device`
- `spec-draft-ngl`
- `spec-draft-n-ubatch`
- Draft MOE

Draft MOE 只对 MOE 草稿或内嵌 MOE 主模型显示；DENSE 草稿不会写入 `spec-draft-*moe`。

### N-gram

支持：

- `ngram-simple`
- `ngram-map-k`
- `ngram-map-k4v`
- `ngram-mod`
- `ngram-cache`

## 参数工具

- 每个参数有 tooltip
- “查看参数”提供逐行解释
- 设置页和模型页支持参数搜索
- 模型页高级区分组折叠
- 原始 preset 可补充未单独建模的参数

## 调参建议

本工具不提供推荐值。建议：

1. 先保证能稳定启动
2. 再调显存和上下文
3. 再调 batch / ubatch / threads
4. 最后调投机解码和 MOE 分层
5. 每轮只改少量参数
6. 用监控和实际任务观察结果
