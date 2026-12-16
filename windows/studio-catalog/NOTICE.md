# 扫描模块来源

`vendor/steam-discovery.mjs` 和 `vendor/wallpaper-scan.mjs` 取自 DSH Wallpaper Engine，版本 1.5.1，提交 `90bf23b9d18f22eb6cf7cd9d1aa61651f756ff77`。文件扩展名由 `.js` 改为 `.mjs`，Steam 发现模块额外导出 `steamProbeDirsP` 以发现所有库。此处只保留 Windows 和 WSL 使用的 Steam 库探测逻辑。上游许可证和版权声明见 `vendor/LICENSE`。

`catalog.mjs` 调用上游项目解析与 Steam 自动发现，提供只读盘点、路径隔离、项目元数据与自定义目录的适配。它不启动渲染器，也不提供媒体服务。场景、网页、视频候选的状态需要真实渲染验证。
