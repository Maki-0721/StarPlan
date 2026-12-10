# 第三方依赖

- Unity glTFast 6.6.0，Apache-2.0。由 Unity Package Manager 按版本获取。[包的许可证](https://github.com/Unity-Technologies/com.unity.cloud.gltfast/blob/main/LICENSE.md)
- Unity Editor 2022.3.62f3c1、内置模块及 Unity UI 1.0.0 按其各自的 Unity 条款使用，由编辑器和包管理器安装。 [Unity 编辑器软件条款](https://unity.com/legal/editor-terms-of-service/software)
- Unity Burst 1.8.21、Collections 1.5.1、Mathematics 1.3.1 是 glTFast 的间接依赖。源码适用 Unity Companion License。Burst 的其他包内容适用 Unity Package Distribution License。完整条款随各包提供。 [Unity Companion License](https://unity.com/legal/licenses/unity-companion-license) [Unity Package Distribution License](https://unity.com/legal/licenses/unity-package-distribution-license)
- Noto Sans SC Regular 2.004，SIL Open Font License 1.1。© 2014–2021 Adobe。随主程序提供的上游静态 OpenType 文件未经修改，使用 Noto CJK 发布版 Sans2.004，提交 523d033d6cb47f4a80c58a35753646f5c3608a78。字体 SHA-256 为 FAA6C9DF652116DDE789D351359F3D7E5D2285A2B2A1F04A2D7244DF706D5EA9。 [上游字体](https://github.com/notofonts/noto-cjk/blob/Sans2.004/Sans/SubsetOTF/SC/NotoSansSC-Regular.otf) [上游许可证](https://github.com/notofonts/noto-cjk/blob/Sans2.004/LICENSE) [随附许可证](Assets/Resources/Fonts/NotoSansSC-OFL.txt)

- Noto Serif SC Bold 2.003，SIL Open Font License 1.1。随程序提供的上游静态 OpenType 字体来自发布版 Serif2.003，SHA-256 为 24693D48BDB9152F0A06B02AF625638A1097ABD6DE4010EBBA027F6E82710527。 [上游字体](https://github.com/notofonts/noto-cjk/blob/Serif2.003/Serif/SubsetOTF/SC/NotoSerifSC-Bold.otf) [随附许可证](Assets/Resources/Fonts/NotoSerifSC-OFL.txt)
- 星星主题的 20 张 PNG 为本项目自绘素材。几何图标和星盘原创绘制，星云背景和竞技场封面为本项目生成的图像。 [素材文件](Assets/Resources/StarUI)
- 12 张特效贴图和 35 张技能图标为本项目原创素材。技能图标使用图像生成，按七位原创英雄的技能与主色绘制。 [特效贴图](Assets/Resources/Vfx) · [人物包](packs/chars)
- 六件通用装备和领域的专属装备使用本项目生成的原创 256 × 256 星空主题图标。 [通用装备](packs/Equipment) · [领域的专属装备](packs/chars/cube_field/icons)
- 两种内置药水和十件基础装备使用本项目生成的原创 160 × 160 幻想装备图标。 [内置装备](Assets/StreamingAssets/default-packs/Equipment)
- 新增的 24 件中件、成装和升级靴使用本项目生成的原创 160 × 160 图标。 [内置装备](Assets/StreamingAssets/default-packs/Equipment)
- 七位英雄的立绘为本项目根据原创 GLB 生成和编辑的图像。破晓的动作构图按复审调整，其余立绘使用人物包随附版本。 [人物包](packs/chars)
- Quaternius Universal Animation Library Standard，CC0 1.0 Universal。采用 `Idle_Loop`、`Jog_Fwd_Loop`、`Pistol_Shoot`、`Sword_Attack`、`Spell_Simple_Shoot`、`Hit_Chest` 和 `Death01` 的骨骼曲线。弓动作以待机曲线为底，在目标骨架上制作持弓、取箭、拉弦和松弦关键帧。运行时资源只含转换后的动作数据。 [作者项目页](https://quaternius.com/packs/universalanimationlibrary.html) · [输入文件镜像](https://github.com/J-Ponzo/gltf-universal-animation-library/tree/e24c23cf2a1323488a3faa226ea7ea21f644b73e) · [随附 CC0 许可](ThirdParty/Quaternius-UAL-CC0.txt) · [动作数据](Assets/Resources/Animations/HumanoidMotions.json)
- 技能动作沿用上述同一版本和 CC0 授权。新增原片段有 `Roll`、`Interact`、`Pistol_Aim_Up`、`Sprint_Loop`、`Punch_Enter`、`Punch_Jab`、`Punch_Cross`、`Jump_Start`、`Jump_Loop`、`Jump_Land`、`Spell_Simple_Enter`、`Spell_Simple_Idle_Loop`、`Idle_Talking_Loop`、`Crouch_Idle_Loop` 和 `Push_Loop`。组合、倒放和重定时只用于表现，位移仍由各技能控制。 [转换程序](Tools/convert-humanoid-motions.py)
- 七位英雄、四个技能实体，以及三路方块场的塔、水晶、三种小兵和四种小野怪，由千机录使用 Tripo3D 生成（付费账号）。水晶的四芒星转动由本项目在原模型基础上制作。 [人物包](packs/chars) · [地图单位模型](Assets/StreamingAssets/default-packs/map/cube_trilane/models)

## 声音素材

默认音效使用 [CC0 1.0 Universal](https://creativecommons.org/publicdomain/zero/1.0/)。第三方音效做了裁切、混音、调音高和淡化，统一为 44.1 kHz 单声道。音乐保留立体声。原始文件名、来源、许可和 SHA-256 见音频台账。[成品目录](Assets/Resources/Audio) · [音频素材台账](ThirdParty/Audio-Sources.tsv)

- **默认音乐由 AI 生成**，都由千机录在本机生成，用了两个模型：
  - 主菜单《向着星海》和选人大厅《整装待发》使用 MiniMax-Music3。《向着星海》带中文女声演唱，歌词由千机录原创；《整装待发》是纯器乐。使用遵守 MiniMax-Music3 Community License。[模型权重发布页](https://huggingface.co/Comfy-Org/MiniMax-Music-3) · [生成与后期程序](Tools/music)
  - 对局开场曲、战斗循环曲和团战曲使用 Stable Audio 3 Medium，都是纯器乐。战斗循环由两段钢琴曲接成，每段后面留一段静音。使用遵守 Stability AI Community License。[模型发布页](https://huggingface.co/stabilityai/stable-audio-3-medium) · [许可说明](https://stability.ai/license) · [提示词与种子](Tools/music/stable-audio-tracks.json)
  - 后期处理只做了裁剪、拼接、淡入淡出和统一响度。
- 资源中还保留本项目原创的程序合成曲《首阵》（CC0 1.0），目前对局不再播放。[合成曲谱与程序](Tools/compose-battle-music.py)
- Kenney 的 *50 RPG sound effects* 和 *Interface Sounds* 提供刀刃、金属和交互提示。使用作者在 OpenGameArt 上传的版本，两份压缩包自带 CC0 许可。[50 RPG sound effects](https://opengameart.org/content/50-rpg-sound-effects) · [Interface Sounds](https://opengameart.org/content/interface-sounds)
- rubberduck 的 *80 CC0 RPG SFX*、*50 CC0 Sci-Fi SFX* 和 *50 CC0 retro / synth SFX* 提供碎石、金属、兽吼、弹道、爆发和合成器提示。[80 CC0 RPG SFX](https://opengameart.org/content/80-cc0-rpg-sfx) · [50 CC0 Sci-Fi SFX](https://opengameart.org/content/50-cc0-sci-fi-sfx) · [50 CC0 retro / synth SFX](https://opengameart.org/content/50-cc0-retro-synth-sfx)
- artisticdude 的 *Battle Sound Effects* 提供弓弦和挥击，选用作者提供的 CC0 授权。[作者发布页](https://opengameart.org/content/battle-sound-effects)
- JaggedStone 的 *Magic Spell SFX* 提供曲调型法术、护盾和治疗声。[作者发布页](https://opengameart.org/content/magic-spell-sfx)
