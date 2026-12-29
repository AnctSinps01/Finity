# Finity · 球壳大气与太阳

## 观察

Play 默认落在日侧。太阳相对星球固定，可以从 City globe 转到夜侧再飞入城区，也可以在 Unity 的 Hierarchy 选中 Preview Sun，修改它相对 Planet Light Frame 的局部旋转。父物体负责在浮动原点切换时换算方向。光源颜色、强度和方向同时控制太阳圆盘、直射光、天空和空气透视。暂未驱动时间。

从约 180–380 公里高度斜看地平线，贴近地表的视线穿过最厚的空气。亮边以内仍能看到透过雾层的城市，外侧蓝光退入黑色空间。太阳落到地平线以下后，高层空气还可以受光。夜侧保留少量冷色环境光以便辨路，地下应急照明独立。行政地图、用途诊断和独立演示保留各自的读图需求。

## 光路

1. [OrbitPreview](Assets/Finity/OrbitPreview.cs) 在城市阴影更新前绑定太阳。相机和场景用局部切线空间、米、Y 朝上。[PlanetAtmosphere](Assets/Finity/PlanetAtmosphere.cs) 管理着色器全局参数、光学查找表和镜头合成，退出时释放资源。当前按单主相机设计。
2. [AirProfile](Assets/Finity/AirProfile.hlsl) 集中定义球半径 6371 公里、大气顶 100 公里、分子与气溶胶标高 8 和 1.2 公里、臭氧层及相函数。消光系数为每公里，太阳视直径约 0.53 度。光学计算用三个颜色波段。
3. [SolarTransmission](Assets/Finity/SolarTransmission.shader) 预积分两张半精度浮点表。第一张以高度和相对地平线的太阳方向查询直射光透过率。第二张对 48 个方向积分，考虑平均地表反射，以各向同性回返光的几何级数近似多次散射。两张表在创建或资源丢失时计算，日夜变化与相机移动复用它们。
4. [PlanetAtmosphere.hlsl](Assets/Finity/PlanetAtmosphere.hlsl) 的 Daylight 负责直射光、天光与局部阴影。ClearAir 把视线裁在球壳入口、出口和可见表面之间，将采样集中到最接近地面的部分，每段视线取 2–16 步。AirSky 与 AerialPerspective 都使用这条光路。行星遮挡太阳，场景几何通过深度遮挡天空。
5. AirPath 输出透过率 T 和入射散射光 L。表面光与空气在线性空间按 L + T × 表面光合成，最后做高光压缩。[AtmosphereBloom](Assets/Finity/AtmosphereBloom.shader) 对画面中的可见高光分五级扩散，独立于物理消光。提高镜头辉光不会把空气变厚。

## 扩展与边界

后续加云时，可以按云层交点切分光路。若近段为 A，远段为 B，总透过率为 Tₐ × Tᵦ，散射光为 Lₐ + Tₐ × Lᵦ。分段时需保留以同一相机为基准的射线起止距离，并在最后统一应用相机响应。云影还应调制直射光。目前只有全球均匀晴空，无云、局部天气、折射或逐波长光谱计算，镜头曝光和颜色响应按画面观感校准。

## 回归

运行 `.\Tools\ValidatePlayStartup.ps1 -Batch`，查看新建隔离副本内的 `SkyReview` 和 `BridgeReview`。测试临时转动同一太阳，比较轨道蓝边、可见和被遮挡的太阳、同一城区的昼夜亮度以及三层远近桥面，结束时恢复光源。运行 `.\Tools\ValidateFoundation.ps1` 检查地块高度守恒、曲面接缝、点选和渲染诊断。
