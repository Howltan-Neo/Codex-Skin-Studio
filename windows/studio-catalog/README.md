# 本地壁纸扫描模块

运行 `node windows/studio-catalog/cli.mjs` 获取 JSON 清单。使用 `--steam-root <绝对路径>` 追加 Steam 库，或使用 `--custom-root <绝对路径>` 追加用户媒体文件、WE 项目或包含这些文件的目录。这两个参数可以重复。

Node 宿主可通过 `createCatalog({ steamRoots, customRoots, autoDiscover })` 获取目录对象。`snapshot()` 返回不包含文件系统路径的清单，`resolveLocal(id)` 供受信任的本地宿主获取文件路径。默认启用 Steam 自动发现。通过 `autoDiscover: false` 可以只扫描明确提供的路径。

文件与预览的存在只表示潜在候选，候选的 `unverified` 状态不代表播放成功。`previous` 表示渲染失败时保留当前外观的候选，是否执行由调用方决定。扫描器不启动渲染、媒体服务器或任何 Application 壁纸。

以后接入媒体服务时，必须在打开文件时重新验证路径及项目目录边界，检查链接与文件身份，控制读取范围和访问权限。`resolveLocal` 不应暴露给网页或不受信任的壁纸。扫描结果只是一次快照，实际文件可能随后被移动或替换。

执行 `node --test windows/studio-catalog/catalog.test.mjs` 运行隔离夹具测试。上游来源见 `NOTICE.md`。
