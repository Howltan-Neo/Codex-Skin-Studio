# Windows 发布后的分支清理

验收跑在 `codex/windows-studio-validation`，发布跑在 `codex/windows-studio-publish`。发布工作流命名为 `Publish the tested Windows installer`，文件名使用 `.github/workflows/publish-windows.yml`，也可使用带数字版本后缀的文件名。发布工作流中保留 `SOURCE_SHA`、`TAG`、`VERIFIED_RUN` 和 `VALIDATION_SHA`，并在匿名下载与摘要核对成功后才结束。

发布成功会启动 `Clean up Windows release branches`。它核对版本标签、公开安装包及校验文件、实际验收运行，以及两条分支对应的提交。分支已有新提交、关联未合并的 PR 或发布未通过时会保留分支。

处理之前已成功发布但尚未清理的版本时，可在 Actions 手动运行同一工作流，填入成功的发布运行 ID。先完成检查，再删除仍对应该运行的远端临时分支。动作可重复执行，已删除的分支不会再次操作。
