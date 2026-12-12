# Codex Skin Studio 初版功能对照

> 这份表格记录最初整合两套项目时的取舍与测试进度。2.0 已经支持实时场景、独立取景、分区玻璃与安装版更新。当前范围和限制见[使用指南](../install-windows.md)与[更新说明](../releases/v2.0.0.md)。

| 功能 | Codex-Dynamic-Skin | DSH Wallpaper Engine | 复用或适配方式 | 优先级 | 验证与当前进展 |
| --- | --- | --- | --- | --- | --- |
| 启动与身份校验 | Store 发现、进程与回环端口核验、Browser ID 绑定 | 由 DSH 宿主管理 | 复用 `common-windows.ps1` 的身份检查。后台热更新要求已有受管会话 | P0 | Store `26.1123.12889.0` 首次真实接入和后台热更新通过。隔离空状态下的热更新拒绝冷启动 |
| 热换肤 | watcher、启动期样式、运行时更新。全量应用先清理旧资源 | 在宿主页面内切换资源 | 复用 watcher 与 renderer。在应用前先解码图片或探测视频首帧 | P0 | Node 和 Chromium 测试。真实 Codex 页面与快速切换压力待测 |
| 本地资源发现 | 独立管理器枚举 Workshop Scene 和 Video | Steam 多库、Workshop、本地项目、资产及自定义路径 | `studio-catalog` 驱动原生缩略图库，按名称和类型筛选，直接应用支持的视频或静态预览 | P0 | 实机库显示 174 项，单击场景缩略图成功应用静态预览 |
| 图片和幻灯片 | PNG、JPEG、WebP 静态主题 | Picture、GIF、Slides 和轮播控制 | 继承静态路径。双图层过渡、图片组与幻灯片还需接入 | P0 | 图片热应用覆盖合成样本。幻灯片仍待实现 |
| Video | MP4/WebM、帧预览、缩放、CDP 分块与 128 MiB 上限 | 代理视频、帧率、缓存、预览及转码 | 继承视频主题，增加应用前解码门控。大文件流式传输、代理链及量化指标需进一步集成 | P0 | Node 覆盖分块、格式和大小。真实 Wallpaper Engine 视频效果待测 |
| Scene | SceneViewer 独立预览与原有托管视频流 | WebWallGL 适配页及 Scene 资产加载 | 固定引擎版本。Windows 受管端先用预览图，SceneViewer 独立预览继续保留 | P0 | WebWallGL 独立 Chrome 中验证 1 个本地动画样本。实时接入、粒子、Puppet、SceneScript、音频响应及多层样本待测 |
| Web | 无受管 Web 引擎 | 独立媒体源、iframe 沙箱及 Wallpaper Engine 属性模拟 | `studio-web` 使用独立 Chromium、随机资源路径、iframe 沙箱、CSP 与请求代理 | P0 | 合成脚本可绘画，测试中的父页面、存储和本机网络访问被拒绝。真实 Web 与 Codex 接入待测 |
| 标签、收藏、隐藏和轮播 | 已保存主题及有限壁纸目录 | picker、分组、清单、删除策略及轮播 | 独立目录已输出稳定 ID，可作为持久库的主键 | P0/P1 | 合法路径、异常和禁用项目有测试。收藏、分组、轮播和 UI 联动待完成 |
| 自动配色 | `makeAdaptivePalette`、图片采样、现有主题色映射 | 主题令牌、预设、图片和视频代表帧 | 继承图片自适应色与显式色。扩展其他引擎采样时按源校验 | P0 | 原有图片链和随机夹具已有测试。跨类型配色与锁定角色待实现 |
| 配色与预设管理 | 主题库、Safe CSS、社区 ZIP 及原生主题模式 | 配色预设、预览、样式分区 | 继承现有导入、播放和框选设置。新版统一模式、独立应用部分预设待实现 | P0/P1 | 主题 schema 与 renderer 定向测试。新预设交互未接入 |
| Codex 全界面 | 共享 CSS、原生令牌及分层选择器 | DSH token 和 surface 适配 | 沿用已有样式，结合实际 Codex 版本建立可测组件映射 | P0 | 上游选择器合同有模拟覆盖。真实深浅、DPI、Diff、授权、文件和终端仍待逐页验收 |
| 内嵌设置与托盘 | Windows 管理器、主题库、PowerShell 托盘 | 设置中心、侧栏入口和状态订阅 | 外观入口接入真实应用菜单栏，提供壁纸透出、面板透明度、弹窗缩放及播放和恢复选项 | P0 | 本机 Store 实测入口、字号和弹窗联动、设置持久化。350px 窄窗的滚动在独立浏览器验证 |
| 配置同步与专注模式 | 主题文件与恢复标记 | 配置命名空间、播放和性能状态 | 保留现有主题文件共享。内嵌与独立管理器托盘共用 Studio 播放状态 | P0 | 在真实 Codex 通过「外观」启用专注，并检查本地写回及菜单同步。实际托盘往返和性能试验待测 |
| 字体与动效 | Codex 原生 UI 保留与已有 CSS | `fonts`、`fx`、`parallax` 等独立包 | 计划通过窄接口按 Codex 令牌与可访问性映射 | P1 | 源码调查完成。选字体、视差和自定义动效未接入 |
| 创意工坊 | 已下载本地引用 | 搜索、下载、独立凭据管理 | 优先完成本地链路。后续评估 DSH 工坊模块 | P1 | 源码调查。联网工坊与身份交互尚未集成 |
| 恢复与安全卸载 | CSS/媒体移除，旧启动和恢复可写 Codex 外观配置 | 以宿主组件卸载为主 | 常规入口与 Codex 配置解耦。热恢复与授权退出受管会话分开 | P0 | PowerShell 身份与进程 mock。真实安装卸载、调试端口和失败演练待测 |
| 液态玻璃 | 半透明 CSS | 独立 `packages/glass`、光学、组件表面与资源管理 | 当前提供已有磨玻璃面板的透明度控制。光学层预留 | 预留 | 面板透明度已实测，光学效果待实现 |

## 上游版本与边界

- 基础工程 `main` 为 `c738d2e40a048f4be3184667d8f29536ce979377`，标签 `v1.9.1`，MIT。参考目录是 `.upstream/Codex-Dynamic-Skin`。主要阅读 `runtime/`、Windows `scripts/`、管理器、主题库、安装器及相关 QA 合同。[上游发布记录](https://github.com/CCDawn/Codex-Dynamic-Skin/releases/tag/v1.9.1)
- DSH `main` 为 `90bf23b9d18f22eb6cf7cd9d1aa61651f756ff77`，提交中的包版本为 `1.5.1`，MIT。参考目录是 `.upstream/dsh-wallpaper-engine`。仓库记录含 PR #455 的宿主外观改造与 Issue #129 的 loopback 媒体兼容问题。[PR #455](https://github.com/elysia395/dsh-wallpaper-engine/pull/455) [Issue #129](https://github.com/elysia395/dsh-wallpaper-engine/issues/129)
- `studio-catalog` 附 DSH MIT 许可证和修改记录。独立探针固定 WebWallGL 3.1.1 与 MediaBunny 1.61.3，其许可证分别为 MIT 和 MPL-2.0。探针依赖和原始壁纸在本地，分发前需复核许可证、对应源码义务及素材版权。
