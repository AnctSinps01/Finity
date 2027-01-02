# Finity · 短期交接

**接续顺序**　先读 [VISION.md](VISION.md) 找回创作方向，再读本页。需要接口、参数和测试说明时查 [README.md](README.md)。**请勿读取已过期的 `GOALS.md`、`STATE.md`。**

## 我们停在这里

**主线进度**　暂缓巨构和城市设计。以 `b95863e` 的画面为基线，优先保持镜头运动时的真实感和连续性。两轮优化已在 `main` 提交，`78ff389` 处理近景流送、日照、落脚与地下剔除，`254929a` 处理运动中的远景绘制和球面地块。目标为本机 1080p 60 帧。晴空中高空七条轨迹的 P95 余量约 3.5–9.3 毫秒，最紧的是 34 公里转头。瞬移加载仍可能停顿。详见[最新验证](#最新验证)。

**天气并行开发**　Gemini 使用本机 `Build/Weather` worktree，`weather` 分支从 `b95863e` 分出。检查时分支头为 `76d842a`，已有全球天气场、双层体积云和阴天漫射。工作区另有未提交的天气演化、参数和检查工具，含未跟踪的 `WeatherFoundation.cs`、`WeatherInspector.cs`、`Resources/WeatherEvolution.compute` 及对应元数据。只读查看，未合并。清理本机测试产物时保留这个独立工作区。天气说明见该分支的 `WEATHER.md`。

**联调关注点**　两边当前改动的文件没有重叠。天气在 `OrbitPreview.OnPreCull` 里先执行 `PrepareWeather()`，再准备远景。近景和两批远景通过 `CityAir.hlsl`、`PlanetAtmosphere.hlsl` 共用天气合成和表面光照。合流后先对照 Clear，再测云海、厚阴天和低太阳角折返，核对 512 米原点切换时云影与街区是否对齐，并复测 10、34 公里转头。留意主批次的像素着色路径中引入 `clip` 或 `discard` 会影响提前深度测试。现有晴空余量不能直接当作天气实测开销。

**近景流送**　[CityStream](Assets/Finity/CityStream.cs) 保持 6200 米进入高度和 6000 米单栋斜距。Play 中先完成可见单元与落脚范围，再由后台准备外圈，主线程每次最多补交四个预加载单元。直接调用 `Follow(position)` 仍会补齐全圈。近景网格保留 CPU 副本，保证独立版能在落脚时创建碰撞体。3072² 日照高度图只重画新增投影和被移除投影覆盖的区域，换原点或重设日照时完整重画。远景仅在相机、投影、范围和数据均未变化时复用可见索引。

**当前重点**　Play 默认进入全球功能场选出的住宅区。全球按同一规则生成，地上建设高度暂设 24 米下限，真实街区仍有低密度区域和空地。**M** 打开菜单，**Walk here / Fly here** 切换落脚与飞行。**City globe** 打开球面，**Use & thickness** 查看八类用途。地图内 **F** 飞到选点，**M** 回到进入地图时的位置。

**用途核对**　[UrbanSurvey](Assets/Finity/UrbanSurvey.cs) 随调查挑出八个代表点，按主用途权重排序，地上不足 400 米的按比例降权。飞行和试验区共用 [BuildingUseView](Assets/Finity/BuildingUseView.cs)，顶点色 alpha 的 0 到 7 对应 Volume.PrimaryUse，开关只改材质。用途已影响生长规则与楼群分配，专用设施形态和运行系统还没做。

**连续城区**　[CityGrid](Assets/Finity/CityGrid.cs) 按 L9 分区确定独立街网与裁边，典型跨度约 5.5 公里，L11 仅负责加载与跨界统计。避免重新按细地块共边旋转。每排 256 米，四排组成一个 1.6 × 1.024 公里的生成单元。[CityFrontage](Assets/Finity/CityFrontage.cs) 生成楼群、平台与连桥，桥头预留 12 米。[CityStream](Assets/Finity/CityStream.cs) 在高度 6.2 公里以内按 L11 引用加载，水平预取半径 7.2 公里覆盖单元对角线和移动余量。按单元中心到相机的三维距离选取 6 公里内的单栋。[CityFlight](Assets/Finity/CityFlight.cs) 保留实际高架与铁路。飞行没有碰撞。步行时用同一批网格提供附近楼体、平台与桥的碰撞。

**真实地下**　飞行时 **G** 选附近竖井，**Q/E** 下井和返回。开挖直接读取本地深度和矿区标志。CityFrontage.Excavations 保存生成单元里的空腔，ExcavationMesh 提取朝内的岩壁。地表模板和 GroundSurface 的碰撞裁剪共用井口。CityStream.Air 按列合并相连空腔。十公里剖面继续作为独立推演。

**分层地块与连续曲面**　[ParcelHeights](Assets/Finity/ParcelHeights.cs) 将 24 米以上的体量分配给子块，在 L1–L15 保持父子地块建设高度按球面面积加权守恒。L1–L5 从 65,536 个 L5 地块向上汇总，更细各层按城镇核心、走廊、功能历史和街区批次分配。覆盖率、代表峰值与主用途另行估算。[ParcelMassStream](Assets/Finity/ParcelMassStream.cs) 在 **3D globe** 与飞行中渲染连续的球面城市轮廓，随投影面积从父块高度过渡到子块高度，轨道拾取仍以连续曲面为基准。地块轮廓保留为超远景和流送中的后备。12 公里只负责球面到飞行的控制切换，快速下降时先加载脚下建筑再做落脚查询。**U** 同步切换八类用途着色。

**街区远景**　[HorizonPlan](Assets/Finity/HorizonPlan.cs) 按 L9 并行规划，最多使用四个工作线程。复用 CityFrontage 的街排、空地、轨道预留与分层高度。低空以 14、42、126 公里三步填充缓存。从 46 公里以上进入时，直接加载街排，下降至 42 公里开始补组团。GrowthPlanner.WriteSurface 复用完整生成路径和净空判定，只保留地上体块，跳过承重关系和地下室。组合小楼时按 GrowthPlanner 的原始批次类别判断，仅合并上下标高相同的完整 XS/S 批次，保留末代不同顶高、M/L 单体、全部平台与连桥。约 35 公里处按单元稳定错开 ±3 公里切换到街排和突出体量。街排只读取规划轮廓，远处高楼位置为近似值。高架按三层真实弧线和分轨断面采样短梁。中远景没有物理碰撞。

**绘制**　[CityHorizon](Assets/Finity/CityHorizon.cs) 随主相机跨越地图和飞行，浮动原点切换只更新坐标变换。每盒 24 字节，另有单元坐标系与可见索引。[CityCull](Assets/Finity/Resources/CityCull.compute) 按斜距选层，分别筛选镜头内实例和场外投影物。按相机和屋顶的切线距离剔除地平线后的体块。可见索引高三位记录相机朝向，间接实例绘制只提交朝向相机的三个面。城区共用 4096²、宽 86 公里的太阳高度图，近处叠加精细阴影。按像素覆盖范围衰减过细的投影和立面明暗差异。

**远处低模**　[RegionalPlan](Assets/Finity/RegionalPlan.cs) 沿用 L9 街网方向与裁边。每个 1600 × 1024 米单元把四排两两合并，最多画两个平顶体块。体块按当地建设高度、覆盖率和主用途估算，不逐栋还原高楼或轨道净空，也不参与碰撞。两个层级共用单元地址，在斜距约 101–120 公里按整单元错开切换。

**城区低模与流送**　在同一 L9 方向内按两列一组汇总最多四个子体块，用占地面积加权估计中心、高度和色调，边缘保留分离的窄条。GPU 按分辨率、镜头投影和俯角，在斜距 126–220 公里间逐组切换，整组父子共用判定。外层独立后台预取至 488 公里，移动约 18 公里刷新，复用 GPU 中未变地区的体块。270–290 公里缓存带外只存父级。最远绘制至 448 公里。随相机升高，球面过渡的起点从约 381 公里提前至 246 公里。球面材质用 [GrowthPlanner 的 256 个代表性街区样本](Assets/Finity/ParcelMassStream.Roofs.cs) 估计屋顶分布，按当地高度和覆盖率调节，保留为超远景和加载后备。

**跨区加载**　同一街区还在缓存里时，按上一次成功上传的版本号取回 GPU 里的连续实例。新街区和升级的组团才传入新盒子，降级可直接复用原街区末尾的街排。每次仍更新单元坐标系、复制范围和高架短梁，GPU 将新旧数据按距离重排进另一份缓冲。高空按斜距换算需要覆盖的地表范围。急降期间组团未到的位置先由街排覆盖。

**阴影更新**　低空每帧最多处理 65,536 个候选体，每个盒子只提交向阳的三个面。新旧两张 RHalf 高度图各有自己的切平面和太阳方向，新图完成后再替换。高空只投影街排时一次完成。额外的显存主要用于实例重排和增量传输，两张阴影图的像素存储总量与原先单张 RFloat 相同。

**轨道渲染**　[CellProjection](Assets/Finity/CellProjection.cs) 为抬高的屋面预留视锥余量。[ParcelMassStream.Fans](Assets/Finity/ParcelMassStream.Fans.cs) 按大圆共边补齐不同层级的边界顶点，平均高度与覆盖率，将中心高度向边界平均值平滑 65%。取消封边侧墙，每个三角形上传 80 字节。[ParcelMass.shader](Assets/Finity/ParcelMass.shader) 与 CPU 拾取按插值高度求球面交点，按相对切点的位置选取近根或远根。显示高度与规划高度分开，规划值继续用于体量守恒。球面底色沿用街区的混凝土均色和解析地面的裸岩色，按建筑覆盖率在线性光空间混合，屋顶分布随像素面积过滤。已删除将建设高度映射为冷暖色的区域贴图及顶点配色。高度保留对形状、遮挡和光程的影响，U 仍可独立查看用途。

**晴空与日夜**　[球壳大气与太阳](ATMOSPHERE.md) 负责 Play 和 City globe 的光照、天空、空气透视及镜头辉光。Preview Sun 的局部朝向固定在行星坐标系中，初始住宅区在日侧。原点移动时先换算太阳方向，再更新城市阴影。独立演示与诊断图层有自己的照明需求。

**高架交接**　[AnalyticPlanet.shader](Assets/Finity/AnalyticPlanet.shader) 用现有弧线距离估算轨床、路肩和中分带，与近场共用太阳和空气透视。细于半像素的带状覆盖不再覆盖整像素的城市深度。实体桥驻留后，飞行时在水平半径 4.05 公里内关闭解析桥面。分叉、弯道和立交的实际几何仍由近场模型负责。Play 检查分别在日侧和夜侧对照 6.3 与 6.1 公里处的三层桥面，输出在 BridgeReview。

**对照样本**　**3D globe** 与实际漫游共用同一套 1:1 自适应地块曲面，拉近至 12 公里时保持俯视进入漫游。滚轮向下缩放在脚下首个可识别屋顶、平台、桥面或地表上方保留 3 米，**Q / E** 保持自由穿行。**3D model at pin** 查看 10 × 1.6 公里试验区，**Section** 从同一份计划切出地上与地下。**Deep works → Cut through pin** 对照深矿。十公里试验带和实际飞行使用同一套场和生长规律，各自有独立的用地边界与布局。

**全球区划**　[行政区划与平台造陆](ADMINISTRATION.md)对应 **M → Demos & tests → Survey atlas → Borders**。**Case study** 跳到两座旧城，**I Towns / II Union** 对照合并前后。进入 Play 时后台计算一次。通过 `(await world.Administration).Cities` 取得 [UrbanSurvey](Assets/Finity/UrbanSurvey.cs)，按球面方向查询或生成选点模型。旧版 Survey Area 与行政归属分开保留。

**城市生长**　[Finity.Planning](Assets/Finity/Planning) 用聚落、资源、铁路邻接和历史推导可跨区的功能分布及 H、D。地上地下合计的球面均值500 米（地上 400.24 米，地下 99.76 米）。旧调查的厚度仍为地上参考值。[Finity.Growth](Assets/Finity/Growth) 按[推导链](GROWTH.md)在试验区生成建筑、平台、桥、井口和开挖。**M → Demos & tests → Survey atlas → Growth** 保留独立六组样本与 **Follow support** 支撑链检查。

**仍待验证**　复查 L9 外沿留白与各用途的空间形态。选一条真实跨界桥，完整走一遍进入、离开、返回和跨层通行。相邻生成单元的地下横廊尚未接通。平台相当于填海造陆，等有可建设板面再登记独立新区，下面旧城依然可查。前面各步骤全部验收合格后再做坍塌。

## 独立演示与历史样例

[现场手册](ATLAS.md) 记录入口、固定地点、工程身份和限制。下面的固定现场在独立演示中保留，全球漫游优先验证空间关系，单体美术以后再细化。

**打开就能看**　按 **M → Demos & tests → Survey atlas** 进入六层调查图，按 **M** 返回世界。**Freight** 沿 F01 矿源、F02 精炼厂、F03 换装场追到 F04 新城，**Section** 看坑口、采光槽或自选短弧。**Survey** 选样本后进入现场，其他点可用 **Explore here**。近场保留岩石地表，旧灰色支路、蓝方格和对应缓存已删除。

**打开就能走**　**F04 walk** 从 300 米铁路进站，上 312 米屋顶再回来。**Pit walk** 沿坡道经过零米，到负 240 米矿廊，再由另一条路回地表。**Save floor** 只保存 F04 当前年代的有效落脚面。现在 300 和 200 米层是有分合和跨线立交的轨道，100 米是原高架。三层都有实体碰撞。

**此前现场**　F02 精炼厂和 F03 换装场也能从 **Freight → Visit works** 进入。F03 保留两条真实运输线，斜穿货场的支线在占地阶段排除了十个候选体块。五处固定现场能切换 II、III、V 三个年代的局部体量。F04 的 **Light well** 入口可看受控日照实验，**Sweep** 扫过 14 到 16 点。详见 [现场手册](ATLAS.md)。

**测试隔离**　[PlayWorld](Assets/Finity/PlayWorld.cs) 只加载全球楼群和真实交通网。[DemoScene](Assets/Finity/DemoScene.cs) 单独管理五个固定现场和检修塔。演示对功能、厚度、占地、地面和护栏的改动不得进入全球生成。按 **M → Demos & tests** 选取演示，**M → Return to world** 退出。

**Crossing** 看两层桥的交错和投影，**Below** 看梁底。**Junction** 俯瞰三岔口，**Bend** 站到同一个弯道内侧。**100 m**、**200 m**、**300 m** 落到对应桥面的其他位置，鼠标转头，WASD 行走。路旁白字牌从这条弧线的起点按公里计数。**Flyover** 看同一铁路的上下跨越。远处仍为原解析概略路带，未加入列车运行和调度。

**Tower view** 看检修塔，**Ground entrance** 从塔前出发。

## 工程落点

项目根目录 `E:\Codes\unity\Finity`，Unity 6000.3.6f1，内置管线，Windows D3D11。现有改动含未提交和未跟踪文件，保留工作区。用户允许为轻量化重构。先核对当前代码，别把旧版实现恢复回来。

| 能力 | 入口与边界 |
|---|---|
| 星球与局部空间 | 半径 6,371,000 米。[PlanetSpace.cs](Assets/Finity/PlanetSpace.cs) 用双精度地心坐标，局部 1 单位等于 1 米，移动约 512 米重设切面。[PlanetAnchor.cs](Assets/Finity/PlanetAnchor.cs) 重放静态锚点。 |
| 地块 | 初始化后用 `SphericalRoadNetwork.Instance.Cells`。[PlanetCells.cs](Assets/Finity/PlanetCells.cs) 提供按位置或编号查单块、父子路径。[CellSpatialQueries.cs](Assets/Finity/CellSpatialQueries.cs) 的 `QueryRadius` 查闭圆盘相交地块，`GetNeighbors` 查同层共边地块。第 1–15 层，默认 15。保留种子和浮点采样顺序，CPU 用双精度平分面裁剪，旧顶点及极靠近边界的归属可能变化。存档需区分生成版本、种子、层级和 64 位路径。 |
| 近场 | [NearField.cs](Assets/Finity/NearField.cs) 独立于视野和渲染树。[CellRanges.cs](Assets/Finity/CellRanges.cs) 按路径区间求差，逐块发送 `Entered` 和 `Left`。步行时通过 `view.Walker.Stream` 获取第 15 层地块，覆盖 500 米，额外预留 16 米并每移动 16 米刷新。退出步行时清空。 |
| 步行 | [GroundSurface.cs](Assets/Finity/GroundSurface.cs) 从根向下，顶点间最大弦长不超过 192 米时共享该父域的局部 Mesh 和 MeshCollider，最深到第 15 层。用 `Ground.ColliderFor(leafId)` 查碰撞体，`Chunks` 按实际物理网格地址索引。卸载时显式解除锚点订阅。[PlanetWalker.cs](Assets/Finity/PlanetWalker.cs) 用 CharacterController 实际移动，按地心脚底位置跨原点。眼高 1.7 米，速度 2 米/秒。[OrbitPreview.cs](Assets/Finity/OrbitPreview.cs) 负责镜头与输入。 |
| 高架 | [BridgeAtlas.cs](Assets/Finity/BridgeAtlas.cs) 与解析运输层共用全球 16,110 条无向弧。三岔口按同层端点连接。[BridgeStream.cs](Assets/Finity/BridgeStream.cs) 按弧和跨度独立加载约 2.6 公里内的桥体。[BridgeMesh.cs](Assets/Finity/BridgeMesh.cs) 同时生成渲染和碰撞网格，桥柱避开低层路带。每段独立锚定。 |
| 检修塔 | [TransferPier.cs](Assets/Finity/TransferPier.cs) 从独立测试副本中选用三条运输弧，用最高层弧线上的里程和横向偏移定位。每层从平台向对应路段作垂线，在同侧护栏开口。[TransferMesh.cs](Assets/Finity/TransferMesh.cs) 生成楼梯、外圈坡道和桁架连廊。楼梯踏面可见，碰撞按连续斜面计算。塔体由桥网独立加载，按水平距离 3.6 公里和桥网自身高度阈值卸载。尚未推广为多塔选址算法。 |
| 规划与产业 | [WorldPlan.cs](Assets/Finity/WorldPlan.cs) 由地图与演示工具按需创建。[IndustrialBelt.cs](Assets/Finity/IndustrialBelt.cs) 从真实轨道交叉处选址。[AtlasView.cs](Assets/Finity/AtlasView.cs) 管地图、选点、图层和图钉。[CitySection.cs](Assets/Finity/CitySection.cs) 管有符号标高和剖面。 |
| 世界与演示 | [ResourceSurvey](Assets/Finity/ResourceSurvey.cs) 提供全球资源与历史输入。[ParcelHeights](Assets/Finity/ParcelHeights.cs) 与 [ParcelMassStream](Assets/Finity/ParcelMassStream.cs) 提供面积守恒的分层地块高度及太空至中远景的 1:1 连续曲面，[CityStream](Assets/Finity/CityStream.cs) 和 CityHorizon 按斜距接管真实楼群与简化建筑。旧产业带、矿坑、[DistrictPlan](Assets/Finity/DistrictPlan.cs) 和年代切换只由调查与演示工具使用。 |
| 铁路 | [RailAlignment.cs](Assets/Finity/RailAlignment.cs) 共享弯道拼接断面，标称半径 1800 和 1200 米。短边与锐角会缩小。真实桥网只给 F04 车站预留对应开口。 |
| 地表和渲染 | 地面第 1–3 层为前缀，其余层保留查询和自适应调度。[CellSubdivision.cs](Assets/Finity/CellSubdivision.cs) 共用细分逻辑，[AdaptiveCellCache.cs](Assets/Finity/AdaptiveCellCache.cs) 按视野更新并上传。GPU 继续绘制解析地面及远处的混凝土色路带。[ConcreteViaduct.shader](Assets/Finity/ConcreteViaduct.shader) 与解析地面共用太阳、城市遮挡与球壳大气。旧红色遮罩仅在渲染诊断中开启。 |

**继续守住的约束**　地块的边界沿大圆短弧连接，子分区受父域约束，能独立重建，边界尚未扣除路宽。上下层和坡道都由实际接触决定脚底高度。高架按运输弧寻址，目前一条弧最多登记一处检修塔开口。特别锐的夹角、极短弧和全部交叉处的支撑尚未逐一验证。上层存档只覆盖 F04 的实心楼面。

## 最新验证

天气工作区的 `Build/WeatherCheck-20270102-184210/WeatherCheck.log` 有 `[WeatherCheck] OK`。本次核对的天气源码与该隔离副本一致。下列计时和画面对照均来自主线晴空版本，尚未与天气工作区联合验证。报告、回放原图和日志保存在本机 `Build` 下，未纳入 Git。

### 中高空运动

- [CityCull](Assets/Finity/Resources/CityCull.compute) 把可见实例分成两批。确定整盒在斜距内时，[CityHorizon.shader](Assets/Finity/CityHorizon.shader) 的主批次可提前做深度测试。边界批次保留逐像素球面距离裁切，高架始终走边界批次。两批共用表面着色，每层增加一份 32 位实例索引缓存。[CellProjection](Assets/Finity/CellProjection.cs) 只对包围球可能触及的平面裁切。地块模板缓存固定规划数据，仍按当帧投影面积计算父子高度过渡。
- 本机 `Build/Continuity-b95863e/horizon.html` 可拖动比较 233 对 1080p 画面，单帧最多 10 个像素任一 RGB 通道差值超过 8。以近景优化后工作区的一轮回放为基线，更新后两轮合计 2620 个连续有效 GPU 完成间隔，最慢 15.90 毫秒。10 公里转头 P95 从 15.16 降至 11.91 毫秒，34 公里从 15.78 降至 13.17 毫秒，90 公里从 14.87 降至 12.70 毫秒。180 公里基线有一组长帧，P95 从 18.41 降至 12.43 毫秒。10 公里垂直俯视旋转 P95 从 6.59 升至 7.38 毫秒。均为预热后离屏计时，跳转首帧另看下方近景记录。
- `Build/PlayStartup-20270102-150132/` 两轮 Play 启停通过。新增从斜视转俯视再返回后内外层可见实例数一致的检查。`Build/Foundation-20270102-150129/` 12 项基础检查全部输出 OK。UrbanCheck 退出时仍报告一项 Persistent 分配未释放，上一轮相同，Play 和两轮独立版计时日志未见此警告。90 公里以上继续优化时，优先观察球面地块拼接和上传成本。

### 近景与地下

- 本机 Core Ultra 7 258V / Arc 140V，Windows 独立版 D3D11 离屏 1920 × 1080，2× MSAA。相对 `b95863e`，1.1 公里飞行三轮 1257 个连续 GPU 完成间隔中，超过 16.67 毫秒的从 79 个降为 0 个，P95 从 17.09 降至 9.56 毫秒。地下步行 P95 从 7.20 降至 2.66 毫秒。10 公里静止斜视从 13.70 降至 11.83 毫秒，转头仍在 15 毫秒左右。
- 从 6250 米降至 6190 米的首帧主循环间隔从 284–298 降至 16.36–18.20 毫秒。直接从 10 公里跳到 1.1 公里仍需 66.63 毫秒，优先补全可见单元。低太阳角快速折返有一帧 16.98 毫秒。上述结果对应第一轮优化，第二轮没有重测近景冷跳转。
- 本机 `Build/Continuity-b95863e/comparison.md` 记录计时、限制和 409 对画面对照，其中 96 帧原尺寸低太阳角折返与 95 帧半尺寸低空飞行均逐像素一致。`Build/Foundation-20270102-144654/` 的 12 项基础检查与 `Build/PlayStartup-20270102-144840/` 的两轮 Play 启停通过，增加首帧可见单元核对和进退两次的整张阴影图比较。

### 早期远景与太阳

- `Build/PlayStartup-20261230-164317/` 对应 `3fb628e`。两轮真实 Play 启停通过，含从 380 公里滚轮下降至 887.04 米屋顶、步行、跨区与资源释放。10 公里横飞 200 帧同步读回，中位耗时 16.62 毫秒、P95 20.72 毫秒。此为编辑器单次观测。
- 同目录 `SkyReview/` 里，`high-globe.png` 的中心区域蓝减红标准差为 0.0172。`sunrise.png` 在 1200 × 720 下测得轨道太阳高亮宽度 12 像素，中心为白色。对照 `low-sun.png` 看低空暖色，`occluded.png` 看行星遮挡。同一城区日夜平均灰度为 0.410 和 0.068。截图与日志只保留在本机，可按[大气回归说明](ATMOSPHERE.md#回归)重跑。

### 前几轮对照

- `Build/PlayStartup-20261230-161100/` 两轮真实 Play 启停通过，含 3400 公里高轨颜色、355 公里城区低模、500 公里释放与 90 公里冷进入。180 公里同机位从 1200 × 720 提到 2400 × 1440 后，外层体块由 77,342 增至 87,200。10 公里横飞 200 帧同步读回，中位数 16.39 毫秒、P95 19.60 毫秒。实拍见 SkyReview。另有 `Build/Foundation-20261230-161125/` 的 FarViewValidation、LightingRenderCheck、UrbanCheck 通过。

- 同机位高轨对照在 `Build/Foundation-20261229-140352/CutReview/`。3400 公里、俯角 77°、太阳仰角 45° 的 `height-blue.png` 与 `rock-blue.png`，中心 216 × 216 像素区蓝减红的标准差从 0.0782 降至 0.0172（RGB 各通道取值 0–1）。此处远景盒与光路表均已释放。另见 `rock-globe.png` 和 `rock-orbital.png`。
- 320 公里版本与 448 公里版本的飞行压力测试记录在同一工程的 `HorizonReviewbase320.log` 与 `HorizonReviewlod.log`。1440 × 864，10 公里高横飞 10.88 公里，200 帧同步读回的中位耗时从 24.39 降至 17.12 毫秒，P95 从 29.96 降至 23.07 毫秒。高空 90 公里连续横飞 216 公里时，外层每 30 帧抽查均达到 448 公里。清空后继续高速移动 828 公里，首批街排后无空帧，外层在首次加载时曾短暂缩至约 404 公里。最后急降时，组团补齐时间从 260 增至 394 毫秒，期间已有街排。上述数据为单次编辑器观测，含 GPU 同步等待，在高轨底色修正前测量。

- `Build/PlayStartup-20261230-112702/` 两轮真实 Play 启停通过。10 公里斜视提交 285,697 个内层和 103,229 个外层实例。180 公里只提交外层 152,237 个实例。检查还覆盖 380 公里释放、90 公里冷进入和急降。相对 105149 的 1200 × 720 同机位 200 帧同步读回，帧耗时中位数从 23.10 增至 25.24 毫秒，P95 从 27.79 增至 32.68 毫秒。包含编辑器和 GPU 等待。
- `Build/Foundation-20261229-140352/HorizonReviewregional.log` 记录 20、45、90 公里高度分别横飞 48、108、216 公里，内层全程覆盖 120 公里，外层每 30 帧抽查覆盖 320 公里。90 公里冷进入后移动 828 公里，首次看到街排后没有空帧，急降回 10 公里约 251 毫秒后组团就位。该目录的 `CutReview/old-slant.png` 与 `shadow-slant.png` 为 68 公里同机位对照。

- `Build/Foundation-20261230-073224/` 的 GrowthCheck、UrbanCheck、MovementValidation、LightingRenderCheck、FarViewValidation 通过。GrowthCheck 新增 64 组地表轮廓逐项比对，覆盖八类用途、轨道净空、带井与无井街排。
- `Build/PlayStartup-20261230-105149/` 两轮真实 Play 启停通过。AtmosphereCheck 在 1200 × 720 下增加跨区 200 帧、阴影图整体替换、90 公里冷进入和急降回 10 公里检查。末次更新传入 90,327 / 1,784,153 个实例，另有坐标系和复制指令。10 公里同机位斜视与俯视实例数仍为 297,848 和 49,879。截图见该目录的 SkyReview。

- `Build/Foundation-20261230-055301/` 十二项基础检查通过。更新阴影坐标和飞行速度后，`Build/Foundation-20261230-055741/` 重跑移动、光照、路网、城市四项通过。`Build/PlayStartup-20261230-055657/` 两轮真实 Play 启停通过，两次都从 380 公里滚轮降到 887.04 米屋顶，切步行后脚底标高 887.05 米。

- 城市远景实拍在 `Build/PlayStartup-20261230-055657/SkyReview/`。住宅区上空 10 公里，1200 × 720，相机下俯 26° 时剔除后提交 297,848 个实例，垂直俯视 49,879 个。两者都没有单栋网格。含预取带的整片缓存里有 2,206,745 栋原始建筑，组团层含平台与连桥共 1,372,196 盒。只有同高小楼整批合并，实际缩减比例受街区和楼型影响。
- 同机对照见 `Build/Foundation-20261229-140352/HorizonReviewmatchedBefore.log`（5ce2de1）和 `HorizonReviewfaces.log`（本次优化）。D3D11 编辑器，1440 × 864，预热后在 10 公里高度横飞 10.88 公里，200 帧逐帧同步读回间接绘制计数，斜距覆盖始终 120 公里。首片街区从 285 降至 125 毫秒，组团范围从 1,717 降至 640 毫秒，完整覆盖从 3,593 降至 1,354 毫秒。P50 从 25.16 变为 25.84 毫秒，P95 从 30.73 变为 30.24 毫秒，P99 从 73.25 降至 33.04 毫秒，峰值从 77.30 降至 33.20 毫秒。改善主要集中在跨区长帧。含编辑器与 GPU 等待，不代表独立运行帧率。
- 同一优化日志另测 20、45、90 公里高度分别横飞 48、108、216 公里，三段均保持 120 公里斜距覆盖。清空远景后在 90 公里高度继续移动 828 公里，首次出现街排后没有空帧。最后直接降到 10 公里，约 251 毫秒后组团就位，此间街排可见。这里的空帧指相机没有提交任何远景盒子。

- `Build/Foundation-20261230-005158/` 十二项通过。UrbanCheck 采样地上最低 24 米，均值地上 400.24 米、地下 99.76 米，L1–L15 父子守恒。跨共边相距 2 厘米的采样点最大高度差 6.7 毫米。
- `Build/PlayStartup-20261230-005244/` 两轮 Play 通过。SkyReview 里有 88、180、380 公里斜视、太阳遮挡及同一城区昼夜对照图。测试临时调整太阳方位，按画面下部取样，日夜平均灰度为 0.441 和 0.063。BridgeReview 覆盖三层高架的日夜交接。纯地面长距离步行用隔离铁路场景避开建筑，真实城区、地下与桥面仍分别检查。
- 380 公里同机位初版见 `Build/Foundation-20261229-140352/SkyReview/a-limb.png`，调整后见 `Build/PlayStartup-20261230-005244/SkyReview/limb.png`。轨道性能记录在 `Build/Foundation-20261229-140352/PerfSyncAirFinal.log`。D3D11 编辑器，1920 × 1080，预热 4 帧后取 12 帧平均，含相机更新、渲染和同步读回。8,900 / 1,600 / 380 公里缩放分别为 11.16 / 23.53 / 27.01 毫秒。

- `Build/Foundation-20261229-145520/` 十二项通过，UrbanCheck 增加跨区往返点选、角台高度和用途着色检查，见 `UrbanReview/globe.png` 与 `UrbanReview/globe-use.png`。`Build/PlayStartup-20261229-145546/` 批处理下两轮 Play 通过，含 380 公里到 892.05 米平台落脚和再入。

- 轨道耗时对照见 `Build/PlayStartup-20261229-143313/PerfSync1.log` 与 `Build/Foundation-20261229-140352/PerfSync3.log`。Unity 编辑器 D3D11，1920 × 1080，固定住宅选点，预热 4 帧后取 12 帧平均。每帧更新相机、渲染并同步回读一个像素。8,900 / 1,600 / 380 公里平移分别从 182.02 / 64.95 / 45.21 毫秒降至 9.85 / 22.49 / 22.71 毫秒。缩放从 173.62 / 65.14 / 47.05 毫秒降至 10.31 / 23.84 / 23.81 毫秒。回读包含 GPU 等待，不能直接换算成游戏帧率。

- `Build/Foundation-20261229-142101/` 十二项通过，图册与角台缓存调整后 `Build/Foundation-20261229-142541/` 的 UrbanCheck、AdministrationCheck、AtlasCheck 复验通过。当前种子地上 400.24 米，地下 99.76 米。下方 800.47 米等记录属于减半前的版本。
- `Tools/ValidatePlayStartup.ps1 -Batch` 在 `Build/PlayStartup-20261229-143313/` 完成两轮真实 Play 启停。住宅样本从 380 公里拉近到屋顶上方 3 米，落脚 892.05 米，计算表面 892.04 米，拉远卸载再单步缩回成功。井底 −98 米，地下横廊 223 米，升降、步行及重载通过。隐藏编辑器窗口模式下延迟回调有时不触发。首轮图形验证见 `Build/PlayStartup-20261229-143022/AtlasReview/`，其中 `screen-27.png`、`screen-28.png` 为 12 公里交接前后，`screen-31.png` 是切换步行后的落脚面。该次回到编辑模式后等待二次启动超时。
- `Build/Foundation-20261229-140352/ZoomReview4.log` 与同目录 `ZoomReview/` 保存同一住宅落点的俯视对照。图片名为缩放指令目标，进入近场后按屋顶净距计算，实际高度以日志为准。看 `12100.png` 和 `11900.png` 对比交接，再看 `5600.png` 与 `2100.png`。真实楼群仍在首次跨过 12 公里时同步生成，渐变只处理画面，首载耗时仍需单独优化。

- `Build/Foundation-20261229-113215/` 十二项全部通过，含新增分层地块高度与自适应角台专项（`Build/Foundation-20261229-113657/UrbanCheck.log` 复验等级上限优化通过）。穷举核对 L1–L5 全量前缀及十处代表位置 L5–L12 的父子球面面积加权高度守恒（误差低于 $10^{-7}$ 米），全球面积均值保持 800.47 米；验证轨道（8,900 km）、区域（380 km）、近城（32 km）自适应角台细分、双精度射线点选及飞行时与近场 67 个 L11 真实楼群地块的零重叠交接。截图见 `UrbanReview/globe.png`、`parcels-380km.png`、`parcels-32km.png`。
- `Build/PlayStartup-20261229-113445/PlayStartup.log` 两轮真实 Play 通过。涵盖 1:1 城市球面在 120 公里高度下的点选、高城近场与远景 473 个角台体量并存、连续拉升越过 12 公里至 42 公里交由角台接管再降回近场恢复楼群，以及地下竖井、三层高架、检修塔、矿坑与车站步行全量回归。

- `Build/Foundation-20261228-204302/UrbanCheck.log` 城镇轴线专项通过。住宅镇 10 × 1.6 公里采样带穿过 7 个 L11 地块，涉及 14 个生成单元，单元内 14,467 栋楼的底角和顶角投回城镇坐标后误差均低于 1 毫米。高城另抽查 46 个由多个地块共同加载的生成单元，含 7,834 栋跨界楼、1,774 块两侧有支撑的跨界板、267 座跨界桥。部分卸载与重建通过。
- `Build/PlayStartup-20261228-204120/` 两轮真实 Play 通过。高城起点 67 个地块订阅 109 个生成单元、341,155 个建筑体块，沿途换块 7 次。日志旧字段 pairs 在这轮代表生成单元数量。住宅飞行截图见 `AtlasReview/screen-25.png`（俯视）和 `screen-26.png`（斜视）。编辑器退出仍有两条 JobTempAlloc 警告。

- `Build/Foundation-20261228-202559/` 十二项通过。八个代表点逐个生成十公里模型，均有对应主用途的建筑。检查单一用途分配、飞行计数、远离再返回后的用途复现和卸载清零。全球抽样 16 万点，含先建工程的地上均值 800.53 米、地下 199.55 米。GPU 对照 4,207 点，主用途零偏差。
- `Build/PlayStartup-20261228-202559/` 两轮真实 Play 通过，含默认城市球面、缩放往返、连续飞行与用途着色。两次高城各载入 310,441 个建筑体块，沿途换块 7 次。截图见 `AtlasReview/start.png`、`screen-23.png`（F02 铁路）、`screen-24.png`（居住试验区）。编辑器进程退出时仍有两条既有的 JobTempAlloc 警告，来源待查。

- `Build/Foundation-20261228-163646/` 十二项通过。UrbanCheck 在高城抽查 144 个共边项目，含 20,726 栋跨界建筑，4,830 块跨界且有两侧支撑的板面，281 座跨界桥。检查了反向生成、支撑、桥头净空、抽样地块归属及重叠、单侧保留、离开 27 公里再返回重建、释放。
- `Build/PlayStartup-20261228-163649/` 两轮真实 Play 通过。高城起点加载 67 块地、229 个项目记录、310,441 个建筑体块，首载分别为 697 和 715 毫秒。两轮沿同一路线各记录 7 次换块。见 `StartupEvents.log` 及 `AtlasReview/screen-19.png` 高城、20 连桥、21 矿区、22 铁路。数据来自当前种子、指定路径与本机，不保证任意地点性能。

- `Build/Foundation-20261228-152038/` 最终版十二项全部通过。较早的一轮行政图对照曾出现 1 个采样点偏差。最终版专项和全量两次均为 5,101 点零偏差。Play 验证在 Unity 编辑器进程关闭时仍有两条 `JobTempAlloc` 警告，与本轮改动前的 `PlayStartup-20261228-120249` 记录一致，来源待查。

- `Build/Foundation-20261228-151912/` 的 UrbanCheck、AtlasCheck、AdministrationCheck 通过。全球 16 万点含四处固定工程抽样，平均地上 800.53 米、地下 199.55 米。新地图 4,207 个 GPU 采样与 CPU 的主导用途一致，H、D 最大差约 0.1 米。见 `UrbanReview/`。单跑用 `.\Tools\ValidateFoundation.ps1 -Checks UrbanCheck`。
- `Build/PlayStartup-20261228-151928/PlayStartup.log` 两轮实际 Play 通过。在 `AtlasReview/` 查 `screen-11.png` 功能、12 总厚度、13–14 高城模型和剖面、15–16 深矿剖面和模型、17–18 全球和区域立体包络。高城样本 T1081 有 15 代、24,839 栋楼、845 块平台、81 座桥。T6529 工业样本地上 1,553 米、地下 2,152 米。

- `Build/Foundation-20261228-120320/` 十一项全部通过。行政区划专项见 `AdministrationCheck.log` 和 `AdministrationReview/`。65,536 个 L5 细胞，196,602 组共边，24,227 组带铁路联系，2,080 个旧城跨根域。四层球面面积一致，5,101 个 GPU 采样与 CPU 查询一致。该次区划构建约 2.83 秒。单跑用 `.\Tools\ValidateFoundation.ps1 -Checks AdministrationCheck`。
- `Build/PlayStartup-20261228-120249/PlayStartup.log` 两轮实际 Play 通过。见 `AtlasReview/screen-8.png` 全球区划、`screen-9.png` 合并区 U1440、`screen-10.png` 旧城 T4217 与 T4218。保留了 Growth、调查图、原高架、车站和矿坑步行回归。

- `Build/Foundation-20261228-113826/` 的 GrowthCheck、AtlasCheck 通过。六个固定样本各验两种种子，另验八种单一功能、裸岩、单独地下开发、固定总厚度、重叠净空和支撑链。默认种子六组各取 50 个高度，普通楼覆盖率相对目标的平均绝对误差分别为 0.92、1.53、1.64、1.53、1.75、1.32 个百分点。见 `GrowthReview/profiles.tsv` 和同目录切片。重跑用 `.\Tools\ValidateFoundation.ps1 -Checks GrowthCheck,AtlasCheck`。
- `Build/PlayStartup-20261228-113904/PlayStartup.log` 两轮实际 Play 通过，含新页面切换、原步行和退出。见同目录 `AtlasReview/screen-5.png` 叠城、`screen-6.png` 矿区、`screen-7.png` 混合区。新试验区仅展示规划体量。

- `Build/Foundation-20261228-033430/` 九项检查全部通过。添加 F02 和 F03 后，专项重跑 `Build/Foundation-20261228-033749/AtlasCheck.log` 通过。检查 12000 个全球点、24 处跨根边界、反向剖面、规划和楼板剖面、分层占地、支线净空与屏幕点选。地图和坐标表在同目录 `AtlasReview/`。
- `Build/PlayStartup-20261228-033752/PlayStartup.log` 两轮 Play 通过。首轮验了五个固定现场、原塔和铁路、F03 支线碰撞净空、任意选点和回访。车站往返 15160 步、24 个地块、1 次原点切换，回程偏差约 1.5 厘米。矿坑往返 30676 步，最低负 239.990 米、4 次切换。第二轮还原了第一轮存下的车站上层。测试按帧批量移动，不能据此推断帧率。
- 现场截图在同目录 `BridgeReview/`。按 `district-0` 到 `district-4` 依次是 F01、F04、R149、F02、F03。另有 `sun-14`、`sun-15`、`sun-16`。同一块楼面三次画面灰度约为 0.43、0.95、0.43。带界面的剖面截图见 `Build/PlayStartup-20261228-033433/AtlasReview/screen-4.png`。
- 暂时保留区域规划厚度和实体落脚面的区别。陌生城区按需启用，固定工程按整片加载。远处轨道是解析概略路带，未模拟列车和真实工业运力。太阳保持行星坐标中的固定方向，暂未模拟时间推进。旧的地块路网和末层蓝色方格已删除。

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

前两条分别验证地块归属和密集近场，第三条含完整十二项，最后一条检查实际 Play 启停、步行与重建。去掉 `-Batch` 还会保存 Play 截图。日志在本机 Build 目录，可能被清理。后续更新本页时，优先替换“我们停在这里”和验证基线，保留 [长期创作笔记](VISION.md) 中的创作脉络。
