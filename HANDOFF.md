# Finity · 短期交接

**接续顺序**　先读 [VISION.md](VISION.md) 找回创作方向，再读本页。需要接口、参数和测试说明时查 [README.md](README.md)。**请勿读取已过期的 `GOALS.md`、`STATE.md`。**

## 我们停在这里

**当前重点**　先看[行政区划与平台造陆](ADMINISTRATION.md)。[Finity.Planning](Assets/Finity/Planning) 已有独立地表区划。按 **M → Survey → Borders** 查看四层，**Case study** 跳到两座旧城，**I Towns / II Union** 对照合并前后。首次打开调查图在后台计算一次，其他调用方也可直接等待 `world.Administration`。旧版 Survey Area 与行政归属分开保留。

**城市生长**　[A 阶段的场](FIELDS.md)与[厚度到平台的推导链](GROWTH.md)已记录。第一版独立程序集 [Finity.Growth](Assets/Finity/Growth) 在局部试验区生成建筑、平台、桥、井口和地下开挖。按 **M → Growth** 看六组十公里剖面，点上图选高度，点下图移切线，**Follow support** 可追到地面。旧地图的厚度仍为地上参考高度，全球 H + D 面积均值约 1 公里是后续目标。

**接下来**　让功能和厚度有条件地跨区延续，接到局部生长。建设标准只作偏好，留住合并前的旧中心。平台相当于填海造陆，等有跨区楼群和可建设板面再划出独立新区，下面旧城依然可查。960 米是标准间距的对照算例。前面各步骤全部验收合格后再做坍塌。

**工程基线**　世界规划已经进入可以从球面追到现场的阶段。[现场手册](ATLAS.md) 记录入口、固定地点、工程身份和限制。设计见 [WORLD.md](WORLD.md)，原定验收顺序见 [ROADMAP.md](ROADMAP.md)。用户喜欢先让世界存在，暂缓单体美术和全局远景。

**打开就能看**　按 **M** 进入六层调查图。**Freight** 沿 F01 矿源、F02 精炼厂、F03 换装场追到 F04 新城，**Section** 看坑口、采光槽或自选短弧。**Survey** 选样本后进入现场，其他点可用 **Explore here**。近场保留岩石地表，旧灰色支路、蓝方格和对应缓存已删除。

**打开就能走**　**F04 | Walk** 从 300 米铁路进站，上 312 米屋顶再回来。**Pit walk** 沿坡道经过零米，到负 240 米矿廊，再由另一条路回地表。**Save floor** 只保存 F04 当前年代的有效落脚面。现在 300 和 200 米层是有分合和跨线立交的轨道，100 米是原高架。三层都有实体碰撞。

**此前现场**　F02 精炼厂和 F03 换装场也能从 **Freight → Visit works** 进入。F03 保留两条真实运输线，斜穿货场的支线在占地阶段排除了十个候选体块。五处固定现场能切换 II、III、V 三个年代的局部体量。F04 的 **Light well** 入口可看受控日照实验，**Sweep** 扫过 14 到 16 点。详见 [现场手册](ATLAS.md)。

**继续可用的底座**　进入 Play 后等地块就绪，点 **Tower view** 看全景。按 Esc 后点 **Transfer 02 | Ground entrance** 到塔前。左边楼梯逐层折返，右边蓝线通向外圈坡道。每个百米平台可以换路或沿黄色箭头走上桥。检修塔会随桥网加载，飞行和普通步行也能从原路网进入。

**Crossing** 看两层桥的交错和投影，**Below** 看梁底。**Junction** 俯瞰三岔口，**Bend** 站到同一个弯道内侧。**100 m**、**200 m**、**300 m** 落到对应桥面的其他位置，鼠标转头，WASD 行走。路旁白字牌从这条弧线的起点按公里计数。**Flyover** 看同一铁路的上下跨越。远处仍为原解析概略路带，未加入列车运行和调度。

进入 Play 后等待地块就绪，点 **Ramp walk** 进入固定测试场。沿黄色箭头按 W 上坡，观察坡中黄色短线处的 Root 编号变化。到顶向右走，再沿坡返回，沿右侧白线从平台下穿过。Esc 释放鼠标，**Restart ramp** 回入口。**Free movement** 切回等高移动，**Orbit mode** 回到俯视。退出步行时卸载设施，**Walk here** 保留普通球面行走。

## 工程落点

项目根目录 `E:\Codes\unity\Finity`，Unity 6000.3.6f1，内置管线，Windows D3D11。现有改动含未提交和未跟踪文件，保留工作区。用户允许为轻量化重构。先核对当前代码，别把旧版实现恢复回来。

| 能力 | 入口与边界 |
|---|---|
| 星球与局部空间 | 半径 6,371,000 米。[PlanetSpace.cs](Assets/Finity/PlanetSpace.cs) 用双精度地心坐标，局部 1 单位等于 1 米，移动约 512 米重设切面。[PlanetAnchor.cs](Assets/Finity/PlanetAnchor.cs) 重放静态锚点。 |
| 地块 | 初始化后用 `SphericalRoadNetwork.Instance.Cells`。[PlanetCells.cs](Assets/Finity/PlanetCells.cs) 提供按位置或编号查单块、父子路径。[CellSpatialQueries.cs](Assets/Finity/CellSpatialQueries.cs) 的 `QueryRadius` 查闭圆盘相交地块，`GetNeighbors` 查同层共边地块。第 1–15 层，默认 15。保留种子和浮点采样顺序，CPU 用双精度平分面裁剪，旧顶点及极靠近边界的归属可能变化。存档需区分生成版本、种子、层级和 64 位路径。 |
| 近场 | [NearField.cs](Assets/Finity/NearField.cs) 独立于视野和渲染树。[CellRanges.cs](Assets/Finity/CellRanges.cs) 按路径区间求差，逐块发送 `Entered` 和 `Left`。步行时通过 `view.Walker.Stream` 获取第 15 层地块，覆盖 500 米，额外预留 16 米并每移动 16 米刷新。退出步行时清空。 |
| 步行 | [GroundSurface.cs](Assets/Finity/GroundSurface.cs) 从根向下，顶点间最大弦长不超过 192 米时共享该父域的局部 Mesh 和 MeshCollider，最深到第 15 层。用 `Ground.ColliderFor(leafId)` 查碰撞体，`Chunks` 按实际物理网格地址索引。卸载时显式解除锚点订阅。[PlanetWalker.cs](Assets/Finity/PlanetWalker.cs) 用 CharacterController 实际移动，按地心脚底位置跨原点。眼高 1.7 米，速度 2 米/秒。[OrbitPreview.cs](Assets/Finity/OrbitPreview.cs) 负责镜头与输入。 |
| 跨区平台 | [RampSite.cs](Assets/Finity/RampSite.cs) 用第 1 层真实共边中点定位，一组近场地块共同引用一个锚点。首块进入加载，末块离开卸载。[WalkwayMesh.cs](Assets/Finity/WalkwayMesh.cs) 生成 36 米水平长、5 米宽、6 米高差的坡道及两层平台。[Walkway.shader](Assets/Finity/Walkway.shader) 在场地局部坐标计算自身投影，加载和太阳方向变化时更新。 |
| 高架 | [BridgeAtlas.cs](Assets/Finity/BridgeAtlas.cs) 与解析运输层共用全球 16,110 条无向弧。三岔口按同层端点连接。[BridgeStream.cs](Assets/Finity/BridgeStream.cs) 按弧和跨度独立加载约 2.6 公里内的桥体。[BridgeMesh.cs](Assets/Finity/BridgeMesh.cs) 同时生成渲染和碰撞网格，桥柱避开低层路带。每段独立锚定。 |
| 检修塔 | [TransferPier.cs](Assets/Finity/TransferPier.cs) 固定选用三条真实运输弧，用最高层弧线上的里程和横向偏移定位。每层从平台向对应路段作垂线，在同侧护栏开口。[TransferMesh.cs](Assets/Finity/TransferMesh.cs) 生成楼梯、外圈坡道和桁架连廊。楼梯踏面可见，碰撞按连续斜面计算。塔体由桥网独立加载，按水平距离 3.6 公里和桥网自身高度阈值卸载。尚未推广为多塔选址算法。 |
| 规划与产业 | [WorldPlan.cs](Assets/Finity/WorldPlan.cs) 在三层桥网连接后与地块初始化并行构建。[IndustrialBelt.cs](Assets/Finity/IndustrialBelt.cs) 从真实轨道交叉处选址。[AtlasView.cs](Assets/Finity/AtlasView.cs) 管地图、选点、图层和图钉。[CitySection.cs](Assets/Finity/CitySection.cs) 管有符号标高和剖面。 |
| 本地工程 | [DistrictPlan.cs](Assets/Finity/DistrictPlan.cs) 查询分层占地和空隙。[DistrictStream.cs](Assets/Finity/DistrictStream.cs) 负责固定现场，[InfillStream.cs](Assets/Finity/InfillStream.cs) 按真实地块生成陌生城区。[Quarry.cs](Assets/Finity/Quarry.cs) 负责退台和真实地下坡道。 |
| 铁路 | [RailAlignment.cs](Assets/Finity/RailAlignment.cs) 共享弯道拼接断面，标称半径 1800 和 1200 米。短边与锐角会缩小。保留原弧线身份和检修塔，另在 F04 里程处开口。 |
| 地表和渲染 | 地面第 1–3 层为前缀，其余层保留查询和自适应调度。[CellSubdivision.cs](Assets/Finity/CellSubdivision.cs) 共用细分逻辑，[AdaptiveCellCache.cs](Assets/Finity/AdaptiveCellCache.cs) 按视野更新并上传。GPU 继续绘制解析地面及远处的混凝土色路带。[ConcreteViaduct.shader](Assets/Finity/ConcreteViaduct.shader) 与解析地面共用局部日照高度图和雾色。旧红色遮罩仅在渲染诊断中开启。 |

**继续守住的约束**　地块的边界沿大圆短弧连接，子分区受父域约束，能独立重建，边界尚未扣除路宽。上下层和坡道都由实际接触决定脚底高度。高架按运输弧寻址，目前一条弧最多登记一处检修塔开口。特别锐的夹角、极短弧和全部交叉处的支撑尚未逐一验证。上层存档只覆盖 F04 的实心楼面。

## 最新验证

- `Build/Foundation-20261228-120320/` 十一项全部通过。行政区划专项见 `AdministrationCheck.log` 和 `AdministrationReview/`。65,536 个 L5 细胞，196,602 组共边，24,227 组带铁路联系，2,080 个旧城跨根域。四层球面面积一致，5,101 个 GPU 采样与 CPU 查询一致。该次区划构建约 2.83 秒。单跑用 `.\Tools\ValidateFoundation.ps1 -Checks AdministrationCheck`。
- `Build/PlayStartup-20261228-120249/PlayStartup.log` 两轮实际 Play 通过。见 `AtlasReview/screen-8.png` 全球区划、`screen-9.png` 合并区 U1440、`screen-10.png` 旧城 T4217 与 T4218。保留了 Growth、调查图、原高架、车站和矿坑步行回归。

- `Build/Foundation-20261228-113826/` 的 GrowthCheck、AtlasCheck 通过。六个固定样本各验两种种子，另验八种单一功能、裸岩、单独地下开发、固定总厚度、重叠净空和支撑链。默认种子六组各取 50 个高度，普通楼覆盖率相对目标的平均绝对误差分别为 0.92、1.53、1.64、1.53、1.75、1.32 个百分点。见 `GrowthReview/profiles.tsv` 和同目录切片。重跑用 `.\Tools\ValidateFoundation.ps1 -Checks GrowthCheck,AtlasCheck`。
- `Build/PlayStartup-20261228-113904/PlayStartup.log` 两轮实际 Play 通过，含新页面切换、原步行和退出。见同目录 `AtlasReview/screen-5.png` 叠城、`screen-6.png` 矿区、`screen-7.png` 混合区。新试验区仅展示规划体量。

- `Build/Foundation-20261228-033430/` 九项检查全部通过。添加 F02 和 F03 后，专项重跑 `Build/Foundation-20261228-033749/AtlasCheck.log` 通过。检查 12000 个全球点、24 处跨根边界、反向剖面、规划和楼板剖面、分层占地、支线净空与屏幕点选。地图和坐标表在同目录 `AtlasReview/`。
- `Build/PlayStartup-20261228-033752/PlayStartup.log` 两轮 Play 通过。首轮验了五个固定现场、原塔和铁路、F03 支线碰撞净空、任意选点和回访。车站往返 15160 步、24 个地块、1 次原点切换，回程偏差约 1.5 厘米。矿坑往返 30676 步，最低负 239.990 米、4 次切换。第二轮还原了第一轮存下的车站上层。测试按帧批量移动，不能据此推断帧率。
- 现场截图在同目录 `BridgeReview/`。按 `district-0` 到 `district-4` 依次是 F01、F04、R149、F02、F03。另有 `sun-14`、`sun-15`、`sun-16`。同一块楼面三次画面灰度约为 0.43、0.95、0.43。带界面的剖面截图见 `Build/PlayStartup-20261228-033433/AtlasReview/screen-4.png`。
- 暂时保留区域规划厚度和实体落脚面的区别。陌生城区按需启用，固定工程按整片加载。远处轨道是解析概略路带，未模拟列车和真实工业运力。太阳为本地受控路径。旧的地块路网和末层蓝色方格已删除。

## 早期验证基线

检修塔验证见 `Build/PlayStartup-20261227-224057/PlayStartup.log` 的 `[Transfer]` 和同目录 `BridgeReview/tower-*.png`。首条路线以 1/20 秒步长从地面上楼，三次穿过连廊，射线确认抵达原桥网碰撞体，最后沿外坡回到地面，共约 3937.5 米。卸载并核对重建顶点后，以 1/60 秒步长反向走全程，三段坡道分别测试贴住外护栏再退回。两条路线各自全程使用同一个角色，不传送。两轮 Play 启停通过。基础检查见 `Build/Foundation-20261227-223915/`，八项通过，后续的护栏碰撞修正在上述 Play 测试验证。

`Build/PlayStartup-20261227-220359/PlayStartup.log` 搜索 `[Bridge]`。首轮 Play 在 100、200、300 米层各走 1.6 公里再折返，回程位置误差最大 10.9 毫米。另在 100 米层沿同一条大圆弧连续走 21,999.12 米，跨 42 次局部原点，脚底距理论球面最大约 10.1 毫米，实测中点高出首尾连线 9.4953 米。长走期间最多同时驻留 46 段。桥下净高抽查、跨三岔口、离开后重建碰撞网格通过。游戏截图见同目录 `BridgeReview/`。这些检查在每帧内批量执行物理小步，不代表实际游玩帧率。

`Build/Foundation-20261227-192714/` 的八项基础检查通过。全球 4096 个采样点通过重建检查，4332 个画面采样点 CPU 与 GPU 归属一致。8 处根区边界的 500 米圆盘覆盖 15688 个采样点，结果包含 244 个中心在圈外的地块。74 对邻接反查通过，其中 39 对跨根区。另测了仅边相切及半径缩小 1 厘米的情况。近场进出各 194 次，转头、改高度与切换原点没有重复加载。

本机编辑模式 `Build/Foundation-20261227-190555/NearFieldCheck.log` 搜索 `[Density]`，对照目录 `Build/Foundation-20261227-190107/`。按末级路径抽样 512 处，查询半径 516 米。以下是单次隔离运行的墙钟时间。稀疏区多走一次物理范围查询，有小幅开销。最密处只测了优化前的范围查询，没有尝试创建十万个碰撞体。

| 起点末级地块数 | 优化后碰撞体数 | 落地耗时（毫秒） | 途中刷新中位数（毫秒） |
|---:|---:|---:|---:|
| 24 | 24 | 9.05 → 12.50 | 0.190 → 0.303 |
| 1019 | 136 | 68.32 → 9.77 | 1.546 → 0.717 |
| 100966 | 209 | 16.82 | 5.185 |

样本最密点 `15/82AAA8FB2`，展开列表查询五次平均 126.09 → 8.31 毫秒。优化后沿途刷新 P95 为 6.005 毫秒，Mono 已用内存采样峰值比起步前多约 2.23 MiB，含测试自身，未计全部原生内存。另一次逐块进出核对各 303849 次。未来若给每个进入的叶块同步生成实体，仍须单独考虑开销。

高架接入后在 `Build/Foundation-20261227-220506/` 重跑八项基础检查，全部通过。4332 个采样点的 CPU 与 GPU 归属仍然一致。

`Build/PlayStartup-20261227-220359/PlayStartup.log` 搜索 `[Vertical]`。两轮 Play 各沿坡道上下跨根区两次，坡中完成一次真实的 512 米局部原点切换。实测上下层高差 6.000 米。脚底与理论表面最大偏差约 14.2 毫米，含约 10 毫米角色碰撞余量。下穿时从眼睛到横梁底约 3.35 米。站坡、护栏、画面遮挡、走远卸载与回程重建检查通过。截图在同目录 `VerticalReview/`。

同一日志搜索 `[Walking]`。两轮普通步行各走 1.6 公里再返回，在每个渲染帧内批量执行小步，合计 128000 次角色移动。沿途采样记录到 205 次换块、4 次跨根区、12 次局部原点切换。最大单步高度变化 0.999 毫米，最大回程偏差 0.629 毫米。两次起点地块均卸载后重建，网格顶点和三角形索引逐项一致。单独禁用碰撞体，角色在 0.2 秒内下落约 0.58 米。测试覆盖指定路线和本机运行环境，不能据此推断全星球地块均无问题或游戏帧率。

```powershell
.\Tools\ValidateFoundation.ps1 -Checks PlanetCellsCheck
.\Tools\ValidateFoundation.ps1 -Checks NearFieldCheck
.\Tools\ValidateFoundation.ps1
.\Tools\ValidatePlayStartup.ps1 -Batch
```

前两条分别验证地块归属和密集近场，第三条含完整十一项，最后一条检查实际 Play 启停、步行与重建。日志在本机 Build 目录，可能被清理。后续更新本页时，优先替换“我们停在这里”和验证基线，保留 [长期创作笔记](VISION.md) 中的创作脉络。
