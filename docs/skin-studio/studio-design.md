# Studio 2.0 界面设计

[实机图册](../showcase/README.md) · [使用指南](../install-windows.md) · [分区玻璃](glass-extension.md)

窗口左侧保留壁纸来源和当前壁纸，中央用来浏览，右侧始终针对选中项。图库上方保留搜索、筛选、视图和排序。播放列表和轮播放在底部。窄窗口可以收起导航或切换预览，放大和缩小共用右上角的位置。

- **选中与应用。** 描边跟随选择，「使用中」只标记已经生效的壁纸。悬停时显示快捷操作，无需重新排列卡片。
- **取景。** 图库按统一比例铺满卡片。预览优先读取完整画面。取景时用 Codex 窗口的实际比例显示结果，再用小图标明取自原画的哪一部分。
- **外观。** 先选区域，再改数值。切换区域不改变滑块次序。浅色与深色共用清晰的焦点提示，内容色只在预览和色板等局部出现。
- **连续输入。** 拖动时先更新预览，结束时保存。隐藏窗口释放预览资源，当前壁纸与播放列表继续运行。

## 十个公开界面参考

| 参考界面 | Studio 中采用的做法 |
| --- | --- |
| [macOS 壁纸设置](https://support.apple.com/guide/mac-help/choose-your-desktop-picture-mchlp3013/mac) | 把完整壁纸库作为默认入口，当前壁纸和轮播设置一眼能找到。 |
| [iPhone 壁纸图库](https://support.apple.com/guide/iphone/change-the-wallpaper-iph3d267104/ios) | 预览从壁纸选择延续到构图和应用。 |
| [macOS 照片图库](https://support.apple.com/guide/photos/browse-your-photo-library-pht53854a251/mac) | 图片是浏览主角，按窗口宽度安排缩略图。 |
| [Lightroom 图库](https://helpx.adobe.com/lightroom/desktop/organize-photos/organize-photos.html) | 同一区域切换缩略图与列表，并保留当前项目。 |
| [Lightroom 编辑](https://helpx.adobe.com/lightroom/desktop/edit-photos/edit-photos.html) | 将构图与画面滤镜分组，滑块旁显示具体数值。 |
| [Figma 右侧属性区](https://help.figma.com/hc/en-us/articles/360039832014-Design-prototype-and-explore-layer-properties-in-the-right-sidebar) | 在固定位置切换右侧设置分类，与选中内容共享上下文。 |
| [Linear 显示选项](https://linear.app/docs/display-options) | 视图选项靠近图库结果，播放管理收进独立菜单。 |
| [Linear 搜索](https://linear.app/docs/search) | 搜索和类型筛选紧邻，打开图库就可输入关键词。 |
| [Raycast 设置](https://manual.raycast.com/settings) | 颜色主题与其他外观分开命名，提供可见的键盘焦点。 |
| [Windows 命令栏](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/command-bar) | 常用操作直接显示，低频管理命令集中，窗口变窄时仍可访问。 |

公开资料用于理解操作方式。应用截图和实际入口见[图册](../showcase/README.md)。
