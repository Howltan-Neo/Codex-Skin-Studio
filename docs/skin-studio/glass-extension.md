# 分区玻璃

在 Windows Studio 或 Codex 壁纸工作区中选择 **外观**。点示意图里的区域，调整该处的玻璃开关、雾化、高光与透明度。参见[界面示例](../showcase/README.md#workspace)。

| 位置 | 配置键 |
| --- | --- |
| 顶部菜单 | `menu` |
| 侧栏 | `sidebar` |
| 会话标题栏 | `titlebar` |
| 输入框 | `composer` |
| 我的消息 | `user` |
| 助手回复 | `assistant` |

`studio-appearance.json` 中的 `glass.regions` 只保存用户覆盖的字段。各区接受布尔值 `enabled`、0 到 24 像素的 `blur`、0 到 100 的 `gloss` 和 `transparency`。调高透明度可以看到更多背景。单项复位移除该字段，本区复位移除这一区域的覆盖项，未设置的值继续跟随默认设置。

[会话层](../../windows/scripts/studio-session.mjs)校验字段与范围。[分区测试](../../windows/tests/studio-regions.test.mjs)覆盖无效输入、保存与复位。[浏览器回归](../../windows/tests/studio-appearance.browser.test.mjs)检查主题、窄面板和连续操作。改动时请一起验证[玻璃覆盖标准](windows-preview.md#玻璃覆盖验收标准)。
