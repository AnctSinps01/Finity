# Finity · 球壳大气与太阳

## 观察

Play 默认落在日侧。太阳相对星球固定，可以从 City globe 转到夜侧再飞入城区，也可以在 Unity 的 Hierarchy 选中 Preview Sun，修改它相对 Planet Light Frame 的局部旋转。父物体负责在浮动原点切换时换算方向。光源颜色、强度和方向同时控制太阳圆盘、直射光、天空和空气透视。暂未驱动时间。

从约 180–380 公里高度斜看地平线，贴近地表的视线穿过最厚的空气。亮边以内仍能看到透过雾层的城市，外侧蓝光退入黑色空间。太阳落到地平线以下后，高层空气还可以受光。夜侧保留少量冷色环境光以便辨路，地下应急照明独立。行政地图、用途诊断和独立演示保留各自的读图需求。

## 光路

1. [OrbitPreview](Assets/Finity/OrbitPreview.cs) 在城市阴影更新前绑定太阳。相机和场景用局部切线空间、米、Y 朝上。[PlanetAtmosphere](Assets/Finity/PlanetAtmosphere.cs) 管理着色器全局参数、光学查找表和镜头合成，退出时释放资源。当前按单主相机设计。
2. [AirProfile](Assets/Finity/AirProfile.hlsl) 集中定义球半径 6371 公里、大气顶 100 公里、分子与气溶胶标高 8 和 1.2 公里、臭氧层及相函数。消光系数为每公里，太阳视直径约 0.53 度。光学计算用三个颜色波段。
3. [SolarTransmission](Assets/Finity/SolarTransmission.shader) 预积分两张半精度浮点表。第一张以高度和相对地平线的太阳方向查询直射光透过率。第二张对 48 个方向积分，考虑平均地表反射，以各向同性回返光的几何级数近似多次散射。两张表在创建或资源丢失时计算，日夜变化与相机移动复用它们。
4. [PlanetAtmosphere.hlsl](Assets/Finity/PlanetAtmosphere.hlsl) 的 Daylight 负责直射光、天光与局部阴影。ClearAir 调用 IntegrateAir，把视线裁在球壳入口、出口和可见表面之间，将采样集中到最接近地面的部分，每段视线取 2–16 步。AirSky 与 AerialPerspective 都使用这条光路。行星遮挡太阳，场景几何通过深度遮挡天空。
5. AirPath 输出透过率 T 和入射散射光 L。表面光与空气在线性空间按 L + T × 表面光合成，最后做高光压缩。[AtmosphereBloom](Assets/Finity/AtmosphereBloom.shader) 对画面中的可见高光分五级扩散，独立于物理消光。提高镜头辉光不会把空气变厚。
6. [SolarDisc](Assets/Finity/SolarDisc.hlsl) 只给天空中的太阳成像。日面保留约 0.53° 的视直径，按各条视线的透过率显色，盘缘有分色的临边昏暗。光晕在日面上中下取样估计透射光量，观察点在大气外时先求球壳入口。按镜头投影调整扩散宽度，广角下高亮部分看起来比日面大，长焦能分辨盘缘。扩散曲线和亮度按当前曝光校准，不修改照亮建筑和大气的方向光。

## 城市远景的空气透视

[CityHorizon](Assets/Finity/CityHorizon.cs) 为当前相机缓存一张 128 × 640 的半精度浮点表，约 640 KiB。左右两半分别保存透过率和散射光。横向采样 64 个切平面距离，纵向按终点高度分为 20 层，每层采样 32 个相对太阳方位。相机位置、太阳方向或能量改变时，使用相同的 IntegrateAir 重新计算，原地转头可以直接复用。[CityPerspective](Assets/Finity/CityAir.hlsl) 在光路之间插值，再与街区、解析地面和球面城市的表面光合成。距离小于 4 公里、超过 460 公里或远景未就绪时直接积分。天空、单栋和近场高架继续直接积分。

该表依赖球对称的空气密度分布，关于太阳和当地竖直方向构成的平面对称。引入局部天气时，需要单独处理不满足这种对称性的光路。

## 扩展与边界

后续加云时，可以按云层交点切分光路。若近段为 A，远段为 B，总透过率为 Tₐ × Tᵦ，散射光为 Lₐ + Tₐ × Lᵦ。分段时需保留以同一相机为基准的射线起止距离，并在最后统一应用相机响应。云影还应调制直射光。目前只有全球均匀晴空，无云、局部天气、折射或逐波长光谱计算，镜头曝光和颜色响应按画面观感校准。

## 回归

运行 `.\Tools\ValidatePlayStartup.ps1 -Batch`，查看新建隔离副本内的 `PlayStartup.log`、`SkyReview` 和 `BridgeReview`。[AtmosphereCheck](Tools/AdaptiveCellValidation/AtmosphereCheck.cs) 临时转动同一太阳，结束时恢复光源。

| 日志标记 | 复查内容 |
| --- | --- |
| `[Solar]` | 在 `sunrise.png` 中检查轨道日面近白，1200 × 720 画面中央一行灰度高于 0.92 的像素数应在 9–18 之间。这个宽度包含内圈光晕。用 `low-sun.png` 检查太阳贴近地平线时变暖。 |
| `[Sky]` | 对照球缘蓝光、行星遮挡太阳前后和同一城区的昼夜亮度。三层桥面的远近对照另存于 `BridgeReview`。 |
| `[Orbit]` | 在 3400 公里高空确认城区光路表已释放，并检查 `high-globe.png` 中央区域的蓝减红标准差小于 0.045，防止高度场配色再次渗入高轨画面。 |

运行 `.\Tools\ValidateFoundation.ps1` 检查地块高度守恒、曲面接缝、点选和渲染诊断。
