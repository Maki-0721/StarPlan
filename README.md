# 星计划

星计划是由千机录制作的 Windows MOBA 主程序。人物、地图、装备、模式和大厅布局通过 `.cns` 文本包加载。仓库里的 `packs/chars` 提供七位原创人物包，可以放到游戏的 `packs/chars` 目录里使用。

用 Unity 2022.3.62f3c1 打开项目。Windows 播放器可通过编辑器方法 `StarPlan.StepOneBuild.WindowsRelease` 构建。运行 `StarPlan.exe` 后，程序会读取同目录的 `packs`。进入「竞技场」打对局，或选测试地图进入试验场。 提交新版本时，把 Unity 的 Player Settings → Version 与提交中的版本号同步。

项目代码采用 [MIT 许可](LICENSE)。依赖、字体和素材的来源见 [THIRD-PARTY.md](THIRD-PARTY.md)。
