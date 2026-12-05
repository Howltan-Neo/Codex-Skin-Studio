# Scene 渲染验证

这是独立实验程序，读取本机已安装的 Wallpaper Engine 场景文件，启动自己的回环服务和临时 Chrome profile，使用 WebWallGL 渲染并采样两次画布。输出包含场景的本地不透明 ID、两帧摘要、非黑像素计数和引擎状态。摘要变化只说明采样画面发生变化，不能单独证明渲染保真或所有 Scene 可用。

先使用 Node.js 22.12 以上及 pnpm 11，在项目根目录执行以下 PowerShell 命令，依赖只会放入项目本地的证据目录。

```powershell
New-Item -ItemType Directory -Force .local-evidence/studio-scene/dependencies | Out-Null
Copy-Item windows/studio-scene/package.json,windows/studio-scene/pnpm-workspace.yaml,windows/studio-scene/pnpm-lock.yaml .local-evidence/studio-scene/dependencies
pnpm --dir .local-evidence/studio-scene/dependencies install --frozen-lockfile --ignore-scripts
node windows/studio-scene/probe.mjs
```

默认选择发现到的最小 `scene.pkg`，可追加 `studio-catalog` 返回的场景 ID 来指定场景。默认使用系统安装的 Chrome，可通过环境变量 `SKIN_STUDIO_PROBE_BROWSER` 指定 Chrome 或 Edge 的绝对路径。程序仅接受 Scene 包，服务不对外监听，不向浏览器返回本机路径。失败时输出异常并返回非零状态。隔离 profile 位于 `.local-evidence/studio-scene`，退出后清理。

实验服务只提供渲染页面、引擎文件、生成的 Scene 元数据和一个本地包。CSP 将页面请求限制在该源，禁止 frame 与表单。该程序使用 WebWallGL 的脚本支持，CSP 允许 `unsafe-eval` 和 blob worker。运行前检查拒绝未知路由、其他 Host 与 POST 请求。它是本地技术验证工具，尚未完成第三方壁纸隔离的产品安全验收，也未接入 Codex。

Studio 原样使用 WebWallGL 3.1.1 的官方浏览器 bundle。其上游构建锁文件将 Mediabunny 固定为 1.56.0，采用 MPL-2.0。本地实验另有独立的 `pnpm-lock.yaml`。对应源码获取方式随便携版和安装版提供，许可和来源见 [引擎源码说明](licenses/SCENE-SOURCE-NOTICE.txt)。实际壁纸的版权归其作者，验证程序保留本机壁纸库文件原样。
