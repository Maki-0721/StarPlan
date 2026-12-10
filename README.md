# 星计划

星计划是一个可以自己装人物、地图、装备和玩法的 Windows MOBA（两队各选英雄，推塔、拆掉对方水晶的对战游戏），由千机录制作。

主程序只负责规则和计算，游戏内容全部是放进文件夹的「包」：装了就有，删了就没。会用记事本就能做一个英雄，不用写代码，也不用装 Unity。

- 一个人就能玩，队友和对手都由电脑控制，最多 7 对 7，有三条路、野怪、能藏人的草丛和装备商店
- 自带 7 位原创英雄、2 位方块示例人物、2 张地图和一个示例模式
- 三篇从零开始的教程：做一个英雄、一件装备、一张地图
- 自带包检查器，写错了会告诉你是哪个文件、哪一行、为什么

## 下载和游玩

到本仓库的 Releases 页面下载 `StarPlan-0.6.6-public-win64.zip`，完整解压后双击 `StarPlan.exe`。需要 64 位 Windows。手机版暂时没有。

怎么玩、怎么装包、怎么做包，都写在[《星计划使用说明书》](星计划使用说明书.md)里。

## 自己做包

发布包的 `packs\templates` 里有六份带注释的模板，复制出来改就行。想看写错了会报什么错，可以翻翻源码仓库 `samples/bad` 里 18 个故意写坏的例子。

包里只有文字配置和图片、模型、声音，运行不了程序。你做的包归你自己，公开发布前请确认素材都是自己做的，或者允许再发布。

## 从源码构建

用 Unity 2022.3.62f3c1 打开项目。Windows 版通过编辑器方法 `StarPlan.StepOneBuild.WindowsRelease` 构建：

```powershell
Unity.exe -batchmode -nographics -quit -projectPath <仓库目录> -executeMethod StarPlan.StepOneBuild.WindowsRelease --output <输出目录>\StarPlan.exe
```

运行时程序会读取 exe 旁边的 `packs` 文件夹，把仓库里的 `packs` 复制过去就能用。提交新版本时，把 Unity 的 Player Settings → Version 同步成新版本号。

### 一键自检

```powershell
.\StarPlan.exe --selftest
```

自检会在前台窗口里用真实的鼠标和键盘操作跑一遍，期间不要动电脑，结束后自动退出。截图和 `results.tsv` 写入 `work/selftest/版本/运行时间/`，可以用 `--selftest-output <目录>` 换地方。退出码 0 表示通过，1 表示有用例失败，2 表示没能保存结果。

## 许可

代码采用 [MIT 许可](LICENSE)。字体、音效、音乐、模型和其他依赖各有自己的来源和许可，见 [THIRD-PARTY.md](THIRD-PARTY.md)。
