# Finity

Finity 是一个地球尺度的城市漫游原型。可以在城市星球上选点飞入跨地块楼群，在同一世界步行、飞行和观察三层交通网。

## 快速体验

1. 用 Unity Hub 添加仓库根目录，以 Unity **6000.3.6f1** 打开项目。打开空场景，点击 **Play**，预览会自动创建。
2. 开场在全球功能场选出的住宅区上空。鼠标环顾，WASD 飞行，Q/E 升降。**M → Walk here** 在脚下落地，**M → Fly here** 离地。
3. **M → City globe** 进入城市球面，点选位置按 **F** 飞过去。**M → Use & thickness** 对照八类用途，**M → Demos & tests → Survey atlas** 进入调查图。地图中按 **M** 返回世界。
4. 在城区按 **G** 对准附近的竖井，**Q** 下降，**E** 上升。用 **M → Walk here** 在井底落脚，飞行时按 **Home** 返回选点。
5. **M → Demos & tests** 收纳检修塔、车站、矿坑等独立演示。**M → Return to world** 退出演示。详见[现场手册](ATLAS.md)。

接手开发时，先读 [长期创作笔记](VISION.md)，再读 [短期交接](HANDOFF.md)。请勿读取已过期的 `GOALS.md` 和 `STATE.md`。

全球规划见 [城市向上生长，星球向下开挖](WORLD.md)，包括六张地图、七档建筑尺度、五个建设时代和十种地区原型。[先存在，再完善](ROADMAP.md) 记录了从球面草图到可步行城市的实施顺序和每一步的验收方式。

## 球面分层道路与漫游底座

Unity 6000.3.6f1，内置渲染管线，Shader Model 4.5，Windows 使用 D3D11。运行时自动创建预览，左键绕球拖动，滚轮指数缩放。星球半径 6,371,000 米。相机高度、道路尺寸和 Unity 局部场景统一使用米。地块细分在 CPU 上完成。部分离线验证仍使用 Compute Shader。

轨道和地面共用[球壳大气与太阳](ATMOSPHERE.md)。在 Play 中旋转 **Planet Light Frame → Preview Sun** 的局部朝向，可以在同一地点观察日出、正午与夜晚。默认太阳相对星球固定，飞越晨昏线也会改变当地日照。大气边缘、远处城区、真实楼群、岩层和高架共用这束光。

全球建设高度暂设 24 米下限，全星球面积加权平均厚度仍为 500 米。滚轮从城市球面进入飞行时保持俯视，12 公里只切换控制方式。到达新地区时后台逐步铺开街区，地表模型随视线斜距变化。

| 相机到街区的距离 | 画面 |
| --- | --- |
| 约 6 公里内 | 单栋楼、平台、连桥和可进入的井口，步行碰撞只在附近生成。 |
| 约 6–35 公里 | 同高的小楼按批次合并，保留高低不同的楼、大楼、平台、连桥和三层高架的立体轮廓。 |
| 约 35–120 公里 | 沿同一街网裁边，按街排生成平顶台地和突出体量，保留道路走廊。 |
| 约 101–220 公里 | 从 101 到 120 公里逐街区换成低模，每两排合为一个平顶体块。 |
| 约 126–448 公里 | 按投影大小在 126 到 220 公里间逐组换成更粗的城区模型。斜看时较早合并，分辨率较高时保留更多街排。最远端随观察高度逐渐过渡到球面。 |
| 更远 | 建设高度场提供连续球面轮廓，和空气透视一起收进地平线。 |

在 10 公里高度，正下方已是组团层。斜看时可见垂直立面和街区投影。**U** 同步切换近处和中远景用途着色。生成和绘制细节见 [HorizonPlan](Assets/Finity/HorizonPlan.cs)、[RegionalPlan](Assets/Finity/RegionalPlan.cs) 与 [CityHorizon](Assets/Finity/CityHorizon.cs)。

## 相机模式

Play 进入统一生成的城区，按 **M** 打开工具。地图模式用左键拖动球面，滚轮调整高度。

**步行**　等地块初始化完成，点 **Walk here** 就能从任意高度落到正下方，视线稍向下。鼠标看向，WASD 行走，速度 2 米/秒，眼睛在角色脚底上方 1.7 米。步行时滚轮不改变高度。按 Esc 暂停并释放鼠标，点面板外恢复，也可以点 **Free movement** 回到等高移动，或点 **Orbit mode** 从当前位置俯视。面板显示当前眼高和已加载地块数。

### 独立测试场 · 从地面走到 300 米高架

点 **M → Demos & tests → Tower view** 看整座检修塔。按 **M → Ground entrance** 到达塔前。按 **M → Return to world** 退出测试。进入楼梯间后不需要再切换模式。

1. 从左侧楼梯进入，看到休息平台的黄色箭头就换到旁边一跑，转身继续上。右侧铁门封着楼梯下方的设备间。
2. 在 100、200、300 米平台可以沿黄色箭头穿过露天桁架连廊，直接走上对应的桥面。要继续上楼，从连廊折返，进门后选向上的一跑。
3. 沿蓝色箭头可换到塔外盘旋坡道。在最高层面向楼梯间时，向左转开始下坡。中间两站横穿平台后继续沿弯道下行。也可以在地面向右上坡，最后从塔内走楼梯下来。

测试使用独立的路网副本。[TransferPier](Assets/Finity/TransferPier.cs) 用三对运输站点定位，按连廊口到大圆弧的垂足计算对应桥栏开口。[TransferMesh](Assets/Finity/TransferMesh.cs) 生成 118 跑楼梯、每跑 15 级。碰撞面沿踏步中线连续铺设，脚下高度由角色碰撞决定。盘旋坡道按内外圆弧生成三角网，中心线半径 11.5 米，净宽约 3.5 米。三条连廊和塔体共享一个局部锚点，在桥网近场内按距塔约 3.6 公里加载或释放。

### 三层混凝土高架

按 **M → Demos & tests** 选择以下入口。

- **Crossing** 飞到 100 米和 200 米两条实际线路的交叉处。**Junction** 从上方看 300 米层的三岔口。两处都能用 WASD 和滚轮继续飞行。**Bend** 步行进入同一处弯道，**Flyover** 看两支轨道的上下跨越。
- **100 m**、**200 m**、**300 m** 直接落在对应层的桥面。前两处向前约 390 米会经过上方的桥。最高层入口靠近公里牌，数字从本条弧的起点开始算。**Below** 从地面仰看 100 米层。**Walk here** 尝试落在下方的楼顶、平台、桥面或地表。
- [BridgeAtlas](Assets/Finity/BridgeAtlas.cs) 直接复用三套球面 Voronoi 边的双精度端点。每条无向弧按不超过 288 米的跨度编号。[BridgeMesh](Assets/Finity/BridgeMesh.cs) 按弧长和横向距离在球面取点，100 米层保留原路面。300 米和 200 米层用 [RailAlignment](Assets/Finity/RailAlignment.cs) 分流，标称转弯半径 1800 和 1200 米，短边或锐角下缩小。两幅轨道绕开三岔中心，部分线路以 38 米高差跨越。[RailMesh](Assets/Finity/RailMesh.cs) 同时生成桥体与步行碰撞。远处保留原大圆弧概略轮廓。
- [BridgeStream](Assets/Finity/BridgeStream.cs) 按玩家位置独立加载桥跨和碰撞体。与真实楼群一起驻留时半径约 4.4 公里，解析路带从 4.05 公里外接续。独立测试场的半径约 2.6 公里，解析路带从 2250 米外接续。真实城区共用 3072² 城市阴影图，独立桥梁试验保留 2048² 局部日照投影。远处不生成实体桥墩。

### 等高移动

运动模式保持当地径向为上方，俯仰限制为-90°到+90°。保存独立切向前向，水平鼠标修改该前向；球面移动时平行运输前向，因此抬头低头至极限或跨极点仍有明确的移动方向，斜向不额外加速。速度为`离地高度(m) × MovementSpeedPerAltitude`，比例常量位于`OrbitPreview.cs`，当前1.0/秒；没有Shift加速。

解析着色和 CPU 调度分别使用位置径向和视线，支持俯视、平视、仰视、黑色天空以及从下方看到高架道路。近地调度采用切平面估计投影面积，并按地平线范围排除远处地块。

运输路带的形状由对应高度球面上到有限大圆弧的米制距离决定，直接与半路宽比较；屏幕导数只提供抗锯齿足迹，不再通过局部屏幕逆变换与平均米/像素共同决定宽度。旧方法在平视各向异性投影下会让路带收弯或鼓起。道路附近小角度距离使用稳定级数，避免GPU反三角近似误差乘地球半径后放大。亚像素宽度按区间覆盖过滤。

`TransportPerspectiveCheck.Run`（源码在`Tools/AdaptiveCellValidation`）使用独立double球面射线求交与300m弧形路带参考遮罩，比较水平、仰15°、俯15°三种视角；使用中性地面防止半透明底色干扰红路遮罩。2026-12-09验证：旧水平视角边缘最大偏差69px，新水平0px、俯仰测试1px；测试的是弧段内部且排除hit/miss轮廓导数边界，不代表所有有限端点或轮廓抗锯齿已证明无误。

`Tools/ValidateMovement.ps1`运行相机数学与实际GPU渲染验证，检查俯仰夹紧、跨极点、等高移动、速度比例、斜向速度、模式切换、天空/地平线与头顶高架，并保存`MovementReview`截图。

## 分区与道路层

- `PlanetDetail.NonPartitioningTransportLayers` 是高架运输路层数；宽度/高度数组与它一一对应。当前三层分别为宽300/200/100m，高300/200/100m。
- 三个运输层各自生成独立的全球球面Voronoi站点、邻接与根查找纹理，分别为256、1024、4096个站点。它们彼此不共享父子划分，也不参与地面建筑细胞生成。
- 地面分区用独立种子生成。前三层作为缓存前缀。CPU 按需细分至第 15 层，节点池有界，几何只依赖种子和父路径。地块不再自动产生灰色小路和蓝白方格。
- GPU 查询保留根站点、邻接和子域查找，用于归属、细分与精度诊断。解析高架按实际交点远近合成。红色仅供 `_AuditTransport` 回归测试。
- [ResourceSurvey](Assets/Finity/ResourceSurvey.cs) 提供全球输入，[UrbanSurvey](Assets/Finity/UrbanSurvey.cs) 按统一规则查询用途与厚度。[WorldPlan](Assets/Finity/WorldPlan.cs) 只供演示工具使用。查询与复查方法见 [ATLAS.md](ATLAS.md)。

## 确定性地块查询

`SphericalRoadNetwork.Instance` 在启动协程完成地面前缀与渲染缓存初始化后可用。输入使用地心坐标或非零方向，查询沿径向落到地表。相机高度、视线、局部原点和当前可见细节层级均不参与编号。

```csharp
using FinityDemo;

// 在 Update 中跟踪脚下地块，仅在换块时取边界。
CellId previous;
void Update()
{
    var world = SphericalRoadNetwork.Instance;
    var view = OrbitPreviewController.Instance;
    if (world == null || view == null) return;
    var id = world.Cells.GetCellId(view.PositionMeters);
    if (id == previous) return;
    previous = id;
    var cell = world.Cells.GetCell(id);
    var district = id.Ancestor(9);
    var frame = view.Space.Frame;
    foreach (var vertex in cell.Vertices)
        UnityEngine.Debug.Log(frame.ToLocal(vertex));
}
```

- `GetCellId(position, level)` 只取编号，支持第 1 到 15 层，默认第 15 层。只需一次性取得完整边界时用 `GetCell(position, level)`。按编号调用 `GetCell(id)` 可以重建视野外的地块。查询不读取 GPU。
- `CellId` 由 `Level` 和 `Path` 组成。首层有 256 个根，每次四分追加两位，最深需要 36 位。存档应同时保存生成算法版本、`world.Cells.Seed`、层级和 64 位路径。不要保存缓存槽号。当前实现以相同版本、种子和运行环境为复现范围。新版平分线和局部原点的计算精度有变化，旧 GPU 版的细层边界可能偏移。
- `Vertices` 是按边界顺序排列的地心坐标，单位为米，相邻顶点之间沿大圆短弧连接。`Center` 是顶点均值沿径向投回球面的点。原始多边形包含道路占地，用于建筑前还需按路宽退让。跨局部原点时重新换算局部坐标，或把模型挂在锚点下。
- `PlanetCells` 和 `AdaptiveCellCache` 共用 `CellSubdivision`。渲染缓存按视野和预算选层，向 GPU 上传变化的节点页、顶点、平分线和有限路段。地面投影改变时还要更新粗域相机坐标。片元着色器继续负责射线求交、查树、路面覆盖、过滤和光照。旧细分内核保留在 `Tools/AdaptiveCellValidation/LegacyGpu` 供对照。

### 半径与共边查询

```csharp
var cells = SphericalRoadNetwork.Instance.Cells;
var feet = OrbitPreviewController.Instance.PositionMeters;
var nearby = new System.Collections.Generic.List<CellId>();
var neighbors = new System.Collections.Generic.List<CellId>();
cells.QueryRadius(feet, 500, nearby);
cells.GetNeighbors(cells.GetCellId(feet), neighbors);
```

- 两个方法都覆盖传入列表，结果按路径升序排列。半径以球面弧长计，包含与闭圆盘相交的整个地块集合。圆心在块内、顶点入圈、有限大圆弧与圆相切都算。半径为零时，落在共边上的点可能返回多块。只要一个归属用 `GetCellId`。
- `QueryRadius` 第四个参数是层级，默认 15。遍历剪去与圆盘不相交的父域，成本仍随结果数增长。查大区域时用较粗层级。邻接限同层的共边地块，长边对面可能有多块，只有点接触的地块不算。几何比较容差为 0.000001 米。
- 查询用原始站点和双精度平分面逐层裁剪球面边界，父边一直传到叶块。渲染沿用原有浮点数据和种子采样顺序。旧版还原的顶点及极靠近边界处的归属可能变化，跨版本存档要注明生成版本。

### 近场与碰撞

`NearField` 只接收地心位置。独立使用时先订阅 `Entered` 和 `Left`，再调用 `Follow(position)`。它先加载新块，再卸载离开的块，`Clear()` 释放全部。回调参数是 `CellId`，可用 `cells.GetCell(id)` 独立重建。中途接入可先遍历 `Active`，列表只在下次更新前有效。

步行使用 `OrbitPreviewController.Instance.Walker.Stream`。默认覆盖脚下 500 米，每移动 16 米更新一次，查询时额外覆盖 16 米。局部原点切换只重放已加载块的锚点。离开步行模式后释放这一套近场对象。整块父域落入查询圆盘时，所有子孙地址构成连续区间。`CellRanges` 用区间求差，`Active` 仍按第 15 层逐块可读，进出通知也保持逐块发送。实际生成内容的成本仍取决于订阅者的工作量。

`GroundSurface` 独立维护同一范围内的物理地面。沿细分树向下走，遇到顶点间最大弦长不超过 192 米的父域，整块共用一个 `MeshCollider`，最深到第 15 层。这个选择只依赖地块几何。通过 `walker.Ground.ColliderFor(leafId)` 查覆盖该叶块的碰撞体，未覆盖时返回 null。`Ground.Chunks` 的键是实际物理网格地址，可能来自不同层级。共享网格会覆盖完整父域，判断叶块是否已进入内容范围请用 `Stream.Active`。

地面三角网按约 96 米的弦长细分并贴回球面，碰撞边缘向外多留约 3 毫米，覆盖邻块浮点位置误差。近场高架独立生成桥面、护栏、桥墩与梁底的碰撞体。角色由 `CharacterController.Move` 驱动，接地、重力、相机高度都取自实际移动结果。切换原点时按双精度脚底位置重放胶囊并同步物理场景。

## 配置

`Assets/Finity/AdaptiveCellCache.cs` 的 `PlanetDetail`：

| 参数 | 当前值 | 说明 |
|---|---:|---|
| NonPartitioningTransportLayers | 3 | 独立高架运输路层数；同时调整宽度表和高度表项 |
| TransportRoadWidthsMeters | [300, 200, 100] | 高架路宽，米 |
| TransportRoadHeightsMeters | [300, 200, 100] | 球面抬高量，米 |
| TransportRoadAlpha | 0.45 | 红色诊断遮罩覆盖比例 |
| MaxLevels | 15 | 地面细胞总层数上限，包含前三层缓存前缀 |
| TargetVisibleCells | 1500 | 面积阈值推导参数，不保证精确数量 |
| ProjectedAspectLimit | 16 | 最长投影跨度平方除以此值，作为调度有效面积下限 |
| ChildGroupBudget | 4096 | 可见树四子节点缓存块上限 |

运输层宽度与高度数组长度必须和层数一致。

## 局部场景与精度

`PlanetVector` 用双精度表示地心坐标或方向。`PlanetSpace.Frame` 是当前地面切线坐标系的快照，Y 轴沿原点法线，X、Z 轴沿切面。位置先在双精度下减去原点，再转换为 Unity 的 `Vector3`。近景中 1 个 Unity 单位等于 1 米。沿球面走 1 km，地面相对原点切平面约下沉 7.85 cm。

下面的例子在当前局部原点前方 100 米处放置静态街区。街区模型和静态碰撞体挂在同一个根对象下。需要保存位置时，保存地心坐标与全局朝向。

```csharp
using FinityDemo;
using UnityEngine;

// 在相机初始化完成后调用一次。chunk 是未绑定的街区根对象。
static void PlaceChunk(GameObject chunk)
{
    var space = OrbitPreviewController.Instance.Space;
    var frame = space.Frame;
    var point = frame.SurfacePoint(0, 100);
    var pose = new PlanetFrame(point, frame.Forward);
    chunk.AddComponent<PlanetAnchor>().Bind(space, point, pose.Rotation);
}
```

- `SurfacePoint(x, z, height)` 的水平输入是从局部原点出发的切向位移，长度按球面弧长解释。`ToLocal` 与 `ToGlobal` 转换空间位置，方向使用对应的 `ToLocalDirection` 与 `ToGlobalDirection`。
- `PlanetSpace.Follow` 在地面投影离开原点 512 米时更换切面，并通过 `Rebased(previous, next)` 通知订阅者。转头和调整高度保留原点。每个静态街区只需一个 `PlanetAnchor`，对象池复用时可以重新绑定或调用 `Unbind()`。锚点不负责加载和卸载。
- 动态物体需要独立处理位置、朝向和速度。位置可用 `next.ToLocal(previous.ToGlobal(position))` 转换。解析球面只提供渲染深度，不能直接用于 PhysX 碰撞查询。静态锚点不接管动态刚体。
- 解析球面与普通不透明 Mesh 共用相机和米制深度。解析高架以最近命中表面写深度。
- `OrbitPreviewController.SetAltitudeMeters` 接受米制高度。GPU 使用全局视线和径向，独立于 Unity 场景原点。仅当地面投影改变时，CPU 才重新投影并上传 4096 个粗域的高低位坐标。

## 平视调度与细分

自适应调度使用 `max(投影面积, 最长像素跨度² / ProjectedAspectLimit)` 作为有效面积，再应用原分裂和合并阈值。默认限制 16，设为 0 可以与面积判据对照。`Tools/ValidateFarView.ps1` 对照平视时的细分。旧蓝白地面格的过滤代码和专项审计已经删除。

## 验证

运行 `.\Tools\ValidateFoundation.ps1` 在 `Build` 下创建隔离项目，验证近场密度、全球地块查询、CPU 与画面归属、移动、静态锚点、遮挡、渲染、光照、缓存、边界精度、远景和全球规划。用 `-Checks PlanetCellsCheck` 单独验证地块、500 米范围、跨区邻接和近场增量通知。

`.\Tools\ValidateFoundation.ps1 -Checks NearFieldCheck` 按地址抽样 512 个末级地块中心，刻意增加小地块的采样机会。分别从固定位置、附近约千块的位置和样本最密处起步，各走 1152 米再返回。检查实际接地、每次刷新后的覆盖、残留和重叠，另将密集区进出通知与展开列表对照。日志搜索 `[Density]`。耗时为编辑模式单线程墙钟时间，`peakMonoDelta` 是刷新时采样的 Mono 已用内存相对起点的最大增量，受验证代码和 GC 影响。`meshBytes` 只统计落地时的 Mesh 对象，均不代表整个进程的峰值。

另跑 `.\Tools\ValidatePlayStartup.ps1 -Batch`，在有图形设备的编辑器中执行两轮 Play。每轮沿不同路线走出 1.6 公里再返回。每帧批量调用实际角色移动，检查每步接地、射线、步长、高差、跨区与切换原点，比较重建网格，最后禁用碰撞体验证角色下落。日志搜索 `[Walking]`。保留两次启动一致性及 GPU 资源释放检查。去掉 `-Batch` 可检查窗口模式。

首轮另运行 [BridgeWalkCheck](Tools/AdaptiveCellValidation/BridgeWalkCheck.cs)。每层往返 3.2 公里，检查接地、原点切换和卸载重建。在 100 米层连续走约 22 公里，测量三次脚底位置确定的弓高，核对起点桥段是否已卸载。另检查桥下净高和 300 米层的三岔口通行。日志搜索 `[Bridge]`，截图在 `BridgeReview/`。

[TransferWalkCheck](Tools/AdaptiveCellValidation/TransferWalkCheck.cs) 以角色移动输入完成两条相反方向的路线。第一条沿楼梯上行，每层走过连廊，在桥面上用射线核对脚下的原桥碰撞体，最终沿坡道下行。卸载再生成后比较碰撞网格顶点，第二条沿坡道上行、楼梯下行。日志搜索 `[Transfer]`，截图在 `BridgeReview/tower-*.png`。

网格测试在远处对比同机位开关单层道路后的颜色差，再在近处检查已知弧段中点。局部精度测试直接使用真实分区的平分面诊断，测量边界位移。运行时仅保留根站点查找纹理和邻接搜索，穷举最近、次近站点的检查在验证项目中执行。

[UrbanCheck](Tools/AdaptiveCellValidation/UrbanCheck.cs) 检查[全球功能与厚度场](FIELDS.md#10全球场初版)、地图读数、选点模型以及连续城区的共边生成、支撑、桥头、跨块引用和重建。运行 `.\Tools\ValidateFoundation.ps1 -Checks UrbanCheck`，图像在隔离副本的 `UrbanReview/`。Play 按 **C → High city → F** 飞入城区，操作见[现场手册](ATLAS.md)。

[AdministrationCheck](Tools/AdaptiveCellValidation/AdministrationCheck.cs) 检查[全球行政区划](ADMINISTRATION.md)。运行 `.\Tools\ValidateFoundation.ps1 -Checks AdministrationCheck`。隔离副本的 `AdministrationReview/` 下有各层地图和同一位置合并前后的对照。Play 入口为 **M → Survey → Borders**。

[GrowthCheck](Tools/AdaptiveCellValidation/GrowthCheck.cs) 验证[独立城市生长模块](GROWTH.md)。运行 `.\Tools\ValidateFoundation.ps1 -Checks GrowthCheck`，在相应隔离项目的 `GrowthReview/` 查看六组剖面、水平切片和每五米统计表。在 Play 中按 **M → Demos & tests → Survey atlas → Growth** 交互查看。

[AtlasCheck](Tools/AdaptiveCellValidation/AtlasCheck.cs) 在第一组测试里检查全球规划、轨道关联、地面与剖面、工程冲突和 GPU 点选。Play 另由 [DistrictWalkCheck](Tools/AdaptiveCellValidation/DistrictWalkCheck.cs) 验证 F04 环线、采坑往返及存档落脚面。两轮 Play 比较地图坐标和地块身份。

```powershell
.\Tools\ValidateAdaptiveCells.ps1
.\Tools\ValidateGridRender.ps1
.\Tools\ValidateLocalPrecision.ps1
.\Tools\ValidatePlayStartup.ps1 -Batch
.\Tools\ValidateFarView.ps1
```

`ValidateGridRender.ps1` 还检查有限运输弧端点、粗细胞归属以及逐层隔离渲染。截图输出为 `Review/layers-50m.png` 和 `Review/layers-200000m.png`。

地面树有限端点回归`Build/AdaptiveCheck-20261115-194708/Fixed.log`通过：端点位于父细胞内及兄弟平分线上，预算耗尽/恢复、冻结和释放检查通过。计时为隔离Camera.Render加ReadPixels墙钟时间，不代表游戏FPS。

旧D3D12 Intel Arc 140V驱动Compute崩溃的复现与D3D11规避记录见`STATE.md`。
