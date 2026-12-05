# Web 壁纸隔离实验

在 Windows 项目根目录运行 `node windows/studio-web/probe.mjs`。需要 Node.js 22.12 及以上、已安装的 Chrome。也可以通过环境变量 `SKIN_STUDIO_PROBE_BROWSER` 指定 Chrome 或 Edge 的可执行文件路径。脚本启动自己的临时浏览器 profile、回环页面服务、拒绝其他目标的本地代理及一个用来验证的回环目标服务。实验结束后关闭服务并删除本次 profile。

夹具是仓库内的合成网页，父页使用随机 capability 路径加载带 `sandbox="allow-scripts"` 的 iframe。iframe 具有不透明来源，其 CSP 限制网络、图像与嵌入。代理只放行实验页面固定路径，拒绝其他 URL 和 CONNECT 隧道。它不读取用户壁纸、Codex、浏览器数据或凭据。

输出中的 `passed` 同时检查画布像素、父页 DOM 和存储无法读取、iframe 自身存储不可用、fetch 失败，以及 `connect-src`、`img-src`、`frame-src` 三类 CSP 违规事件。夹具向另一个回环测试服务尝试导航，目标服务的请求数必须为零。脚本单独验证代理对这个目标返回 403。由于本次浏览器未向代理发出该导航请求，不能据此判断是哪一层阻止了导航。

合成下载允许资源请求到固定测试端点。浏览器配置把任何下载限于临时 profile，并通过 DevTools 监视下载事件。通过条件是未产生下载事件及下载文件。未知路径和目录穿越测试需要返回 404。

这是实验验证而非生产隔离层。尚未覆盖 WebRTC/UDP、DNS 泄露、重定向、弹窗、浏览器扩展、Service Worker、WebSocket 等所有出网途径，未测试真实第三方 Web 壁纸，也没有接入 Codex。代理和策略必须在实际宿主下独立实施并通过安全测试后才能用于不受信任的壁纸。实验中 sandbox 不含 `allow-downloads`，若未来修改该策略需要重新验证。
