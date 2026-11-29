# 星计划

星计划是由千机录制作的 Windows MOBA 主程序。人物、地图、装备、模式和大厅布局通过 `.cns` 文本包加载。仓库里的 `packs/chars` 提供七位原创人物包，可以放到游戏的 `packs/chars` 目录里使用。

用 Unity 2022.3.62f3c1 打开项目。Windows 播放器可通过编辑器方法 `StarPlan.StepOneBuild.WindowsRelease` 构建。运行 `StarPlan.exe` 后，程序会读取同目录的 `packs`。进入「竞技场」打对局，或选测试地图进入试验场。 提交新版本时，把 Unity 的 Player Settings → Version 与提交中的版本号同步。

项目代码采用 [MIT 许可](LICENSE)。依赖、字体和素材的来源见 [THIRD-PARTY.md](THIRD-PARTY.md)。

## Windows 一键自检

每轮用本轮的 Windows 成品和相邻的 `packs` 运行一次自检。

```powershell
.\StarPlan.exe --selftest
```

游戏会用前台窗口接收真实的鼠标和键盘事件。运行期间把焦点留在游戏窗口。自检使用单独的设置和缓存，结束后退出并给出状态码。正常启动无需这个参数。

分项截图、`results.tsv` 和带编号标题的 `overview.png` 写入 `work/selftest/版本/运行时间/`。可以用 `--selftest-output <目录>` 指定 `selftest` 根目录。项目根目录有 `packs-local` 时也检查本地七席模型地图和本地人物。可用 `--selftest-local <包路径>` 指定本地包。退出码为 0 表示自检通过，1 表示有用例失败，2 表示未能保存自检产物。
