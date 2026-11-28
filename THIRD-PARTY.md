# 第三方依赖

- Unity glTFast 6.6.0，Apache-2.0。由 Unity Package Manager 按版本获取。[包的许可证](https://github.com/Unity-Technologies/com.unity.cloud.gltfast/blob/main/LICENSE.md)
- Unity Editor 2022.3.62f3c1、内置模块及 Unity UI 1.0.0 按其各自的 Unity 条款使用，由编辑器和包管理器安装。 [Unity 编辑器软件条款](https://unity.com/legal/editor-terms-of-service/software)
- Unity Burst 1.8.21、Collections 1.5.1、Mathematics 1.3.1 是 glTFast 的间接依赖。源码适用 Unity Companion License。Burst 的其他包内容适用 Unity Package Distribution License。完整条款随各包提供。 [Unity Companion License](https://unity.com/legal/licenses/unity-companion-license) [Unity Package Distribution License](https://unity.com/legal/licenses/unity-package-distribution-license)
- Noto Sans SC Regular 2.004，SIL Open Font License 1.1。© 2014–2021 Adobe。随主程序提供的上游静态 OpenType 文件未经修改，使用 Noto CJK 发布版 Sans2.004，提交 523d033d6cb47f4a80c58a35753646f5c3608a78。字体 SHA-256 为 FAA6C9DF652116DDE789D351359F3D7E5D2285A2B2A1F04A2D7244DF706D5EA9。 [上游字体](https://github.com/notofonts/noto-cjk/blob/Sans2.004/Sans/SubsetOTF/SC/NotoSansSC-Regular.otf) [上游许可证](https://github.com/notofonts/noto-cjk/blob/Sans2.004/LICENSE) [随附许可证](Assets/Resources/Fonts/NotoSansSC-OFL.txt)

- Noto Serif SC Bold 2.003，SIL Open Font License 1.1。随程序提供的上游静态 OpenType 字体来自发布版 Serif2.003，SHA-256 为 24693D48BDB9152F0A06B02AF625638A1097ABD6DE4010EBBA027F6E82710527。 [上游字体](https://github.com/notofonts/noto-cjk/blob/Serif2.003/Serif/SubsetOTF/SC/NotoSerifSC-Bold.otf) [随附许可证](Assets/Resources/Fonts/NotoSerifSC-OFL.txt)
- 星星主题的 20 张 PNG 为本项目自绘素材。几何图标和星盘原创绘制，星云背景和竞技场封面为本项目生成的图像。 [素材文件](Assets/Resources/StarUI)
- 12 张特效贴图和 35 张技能图标为本项目原创素材。技能图标使用图像生成，按七位原创英雄的技能与主色绘制。 [特效贴图](Assets/Resources/Vfx) · [人物包](packs/chars)
- Quaternius Universal Animation Library Standard，CC0 1.0 Universal。采用 `Idle_Loop`、`Jog_Fwd_Loop`、`Pistol_Shoot`、`Sword_Attack`、`Spell_Simple_Shoot`、`Hit_Chest` 和 `Death01` 的骨骼曲线。射击曲线改为左手持弓、右手拉弦的姿态。运行时资源只含转换后的动作数据。作者版授权和固定版本输入见下方链接。 [作者项目页](https://quaternius.com/packs/universalanimationlibrary.html) · [输入文件镜像](https://github.com/J-Ponzo/gltf-universal-animation-library/tree/e24c23cf2a1323488a3faa226ea7ea21f644b73e) · [随附 CC0 许可](ThirdParty/Quaternius-UAL-CC0.txt) · [动作数据](Assets/Resources/Animations/HumanoidMotions.json)
- 技能动作沿用上述同一版本和 CC0 授权。新增原片段有 `Roll`、`Interact`、`Pistol_Aim_Up`、`Sprint_Loop`、`Punch_Enter`、`Punch_Jab`、`Punch_Cross`、`Jump_Start`、`Jump_Loop`、`Jump_Land`、`Spell_Simple_Enter`、`Spell_Simple_Idle_Loop`、`Idle_Talking_Loop`、`Crouch_Idle_Loop` 和 `Push_Loop`。组合、倒放和重定时只用于表现，位移仍由各技能控制。 [转换程序](Tools/convert-humanoid-motions.py)
- 七位英雄、四个技能实体，以及三路方块场的塔、水晶、三种小兵和四种小野怪，由千机录使用 Tripo3D 生成（付费账号）。水晶的四芒星转动由本项目在原模型基础上制作。 [人物包](packs/chars) · [地图单位模型](Assets/StreamingAssets/default-packs/map/cube_trilane/models)

