# Finity 球面分层道路

Unity 6000.3.6f1，内置渲染管线，要求 Compute Shader / Shader Model 4.5。Windows 使用 D3D11。程序运行时自动创建预览：左键绕球拖动，滚轮指数缩放；HUD 中高度以米显示。星球半径按6371km解释，但运行时采用半径10的缩放场景单位。

背景为纯黑。解析球面按 Preview Sun 的方向、颜色和强度计算 Lambert 明暗，并保留0.08环境亮度；地面道路、蓝白方格统一按基础球面法线受光，高架红路按对应高度球面的法线受光后合成。光照是表面昼夜明暗，不包含高架道路投向地面的几何阴影。`Tools/AdaptiveCellValidation/LightingRenderCheck.cs` 检查左右太阳方向切换及黑色背景；几何/配色回归固定中性照明以保持分类阈值稳定。

## 分区与道路层

- `PlanetDetail.NonPartitioningTransportLayers` 是高架运输路层数；宽度/高度数组与它一一对应。当前三层分别为宽300/200/100m，高300/200/100m。
- 三个运输层各自生成独立的全球球面Voronoi站点、邻接与根查找纹理，分别为256、1024、4096个站点。它们彼此不共享父子划分，也不参与地面建筑细胞生成。
- 地面分区由独立随机种子生成。前三层地面前缀用于缓存入口；这些构造域的外边界和下一次四分的内部边共同组成第4层地面分区道路，统一使用60m宽度。GPU继续细分至15层。节点池有界，细胞几何按父路径稳定生成，不依赖邻块已生成结果。
- 总层数上限15。地面第4至15层路宽为60、55、50、45、40、35、30、25、20、15、10、5米。第15层5米道路覆盖在9.5m蓝色方块与0.5m纯白间隙之上。
- 地面粗细胞纹理只作搜索种子；shader先沿独立地面根邻接爬山，再精确比较两层子站点，得到4096个缓存入口之一。不能直接把512×256纹理的粗标签当成最终归属，否则边界附近会进入错误树、产生尖楔空区和长线。
- 蓝白方格先铺底，第4–15层灰路随后覆盖，高架红路最后合成；灰路优先级高于蓝格。
- GPU每个父节点缓存实际兄弟边段的两个局部端点，父域内所有像素评估相同的六条候选边，子细胞选择只控制继续查询哪棵子树。地面路段采用球面局部米制度量和平端口；取消到端点的圆形距离扩张，因此没有自动转弯/垂直接驳。子路终点由更高优先级父道路遮住。运输层仍用凸包对偶端点限定有限大圆弧。节点几何按父路径独立生成，不依赖邻块缓存。
- 不再绘制无固定宽度的细胞分割线。高架运输路是在半径6371km加对应高度的球面上按固定米制宽度解析绘制，红色半透明；地面路在基础球面上按固定宽度绘制浅灰色；末层方格按叶细胞第一条边定向，受终端细胞边界裁剪。不同终端块独立定向/定相，网格不保证跨块对齐。

## 配置

`Assets/Finity/AdaptiveCellCache.cs` 的 `PlanetDetail`：

| 参数 | 当前值 | 说明 |
|---|---:|---|
| NonPartitioningTransportLayers | 3 | 独立高架运输路层数；同时调整宽度表和高度表项 |
| TransportRoadWidthsMeters | [300, 200, 100] | 高架路宽，米 |
| TransportRoadHeightsMeters | [300, 200, 100] | 球面抬高量，米 |
| TransportRoadAlpha | 0.45 | 高架红色覆盖比例 |
| GroundRoadWidthsMeters | [60…5] | 第4至15层道路宽度，每层减5m |
| FinalTileSizeMeters | 9.5 | 末层蓝色方块边长 |
| FinalGapWidthMeters | 0.5 | 末层白色间隙 |
| MaxLevels | 15 | 地面细胞总层数上限，包含前三层缓存前缀 |
| TargetVisibleCells | 1500 | 面积阈值推导参数，不保证精确数量 |
| ChildGroupBudget | 4096 | GPU四子节点缓存块上限 |

前缀数组长度与`NonPartitioningTransportLayers`检查一致；地面路宽数组长度必须是`MaxLevels - NonPartitioningTransportLayers`，第15层同时包含道路和方格。

## 精度

相机旋转以double累计。CPU把相机朝向投影到各地面粗域，并上传高低位局部坐标；GPU在节点局部坐标中先做相对运算再细分/查询。球面像素求交和道路着色继续用float，但不把高架运输道路传入地面细胞生成。地球米制基准由`EarthRadiusMeters=6371000`统一换算，运行时场景半径为10。

## 验证

```powershell
.\Tools\ValidateAdaptiveCells.ps1
.\Tools\ValidateGridRender.ps1
.\Tools\ValidateLocalPrecision.ps1
.\Tools\ValidatePlayStartup.ps1
```

`ValidateGridRender.ps1` 目前还检查有限运输弧端点、粗细胞归属以及逐层隔离渲染。最新日志`Build/GridRender-20261115-201356/AuditFinal.log`：旧粗纹理直接查询有19716个越出所选叶多边形的像素；精确查询在四个视角（含89°近极区）均为0。独立运输层分别单独渲染，两视角红色像素合计1884/3858/7506；站点数仍为256/1024/4096，有限无向弧总数16110。50m截图中蓝格490425像素、白缝46905像素、覆盖在格网上的灰路51169像素。截图输出仍为`Review/layers-50m.png`和`Review/layers-200000m.png`。

地面树有限端点回归`Build/AdaptiveCheck-20261115-194708/Fixed.log`通过：端点位于父细胞内及兄弟平分线上，预算耗尽/恢复、冻结和释放检查通过。计时为隔离Camera.Render加ReadPixels墙钟时间，不代表游戏FPS。

旧D3D12 Intel Arc 140V驱动Compute崩溃的复现与D3D11规避记录见`STATE.md`。
