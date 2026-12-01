# FrontierTale Performance Mod (BepInEx IL2CPP)

给 Unity 2022.3.60f1c1 / IL2CPP 游戏 **FrontierTale** 做的性能插件，目标是在老显卡
（NVIDIA GeForce 610M, 1GB, Fermi 世代）上把**真实游戏场景**的帧数提上去，而**不降低输出分辨率、
不降低 URP 内部渲染比例**（UI 和中文文字保持清晰）。

当前版本：**6.0.0**

---

## 1. 一句话结论

**唯一稳定有效、且跨过 vsync 台阶的杠杆：把 URP 的 `RenderingMode` 从 Forward+ 改成 Forward。**

实测（1366×768、渲染比例 100%、vsync 关、同一场景 ABAB 交替采样）：

| 场景 | Forward+（游戏默认） | Forward（本插件） | 提升 |
|---|---|---|---|
| 剧情/大地图 | 66.8 ms / 15.0 fps | 33.4 ms / 29.9 fps | **+99%** |
| 遗迹空地 | 50.1 ms / 20.0 fps | 33.4 ms / 29.9 fps | **+50%** |
| 密林 | 66.8 ms / 15.0 fps | 50.1 ms / 20.0 fps | **+33%** |

画面抽检无黑屏、无丢光、无粉色，中文字体与 UI 清晰。

**其余所有开关实测收益 ≈ 0%（≤0.1%）**，见第 4 节——不是"没试"，是试过并记录了数据。

---

## 2. 为什么以前"改什么都没变化"

两个坑，缺一不可：

1. **vsync 把帧时间量化成 16.7ms 的整数倍**（83.4 / 66.8 / 50.1 / 33.4）。
   游戏在画质档位 4 下 `QualitySettings.vSyncCount = 1`，而且会在渲染前反复把它写回来。
   结果是：真机能跑 19fps，显示出来就是 15fps；任何没跨过一个 16.7ms 台阶的优化，测出来就是 0.0%。
2. **URP 在创建 renderer 时就把 `UniversalRendererData` 的字段拷贝走了**，
   运行时直接改 `RenderingMode` / `postProcessData` 完全无效，必须置 `isInvalidated` 让 renderer 重建。

本插件对这两点的处理：
- `QualitySettings.vSyncCount = 0` 直接写在 **URP 渲染钩子（`RenderCameraStack` 前缀）里**，每帧渲染前压一次；
- 改完 renderer 数据后写 `ScriptableRendererData.isInvalidated`（偏移 `0x18`）触发重建，并加 **2 秒冷却**
  防止连续重建把游戏拖死。

---

## 3. 已实现的功能

| 类别 | 内容 |
|---|---|
| 分辨率 | 把游戏自己的分辨率表改写成 1366×768 / 1024×576 / 819×460 / 683×384 / 640×360，并每秒锁定（游戏会抢回去） |
| 渲染管线 | `RenderingMode`（Forward / Deferred / Forward+）、HDR、MSAA、depth/opaque texture、阴影全套、额外光源、LOD CrossFade、ShEval、Light Cookies、ReflectionProbe |
| 相机 | 通过 Harmony 钩 `URP.RenderCameraStack` 拿到相机，可改 `renderPostProcessing` / `renderShadows` / 抗锯齿 / 远裁剪 |
| 后处理 | 6 个 `ScriptableRendererFeature`（TranslucentImageBlur / Outline / RenderObjects×2 / InfernoHalberdShade / HeavyHammerDepth）全部禁用 |
| 着色器 | `Shader.globalMaximumLOD`（100 安全，50 会全变粉） |
| 工具 | `bench`（单段采样）、`sweep`（自动 ABAB 交替对比）、`dumpassets`（URP 资产全量 dump）、命名管道实时调参、F8 中文面板 |

管道名：`\\.\pipe\FrontierTalePerf`，协议 `KEY=VALUE` / `GET_PARAMS` / `bench N` / `sweep KEY A B 窗口数 秒数`。

---

## 4. 实测清单（不要再重复踩）

### 4.1 有效
- `RenderingMode: Forward+ → Forward`：**+33% ~ +99%**（本轮唯一跨台阶的改动，已设为默认）
- `Screen.SetResolution` / 改写 `V.GameSettings.DisplaySettingResolutionValues`：能稳定锁分辨率
- 6 个 RendererFeature 全禁用、阴影全套关闭、HDR/MSAA/depth/opaque 关闭：从 v1 起一直有效，保留

### 4.2 实测无效（≤0.1%，低于一个 vsync 台阶）
- `postProcessData = null`（后处理整条链关掉）→ 0.0%（**且会导致游戏卡死，已禁用**）
- 相机级 `m_RenderPostProcessing = 0` → 0.0%
- `ShEvalMode: Auto → PerVertex` → 0.0%
- `AdditionalLightsRenderingMode: PerVertex → Disabled` → 0.0%
- `EnableLODCrossFade: 开 → 关` → 0.0%
- `SupportsLightCookies: 开 → 关` → 0.0%
- 相机级 `renderShadows=0 / antialiasing=0 / depth/opaque override` → 0.0%
- 主光 / 额外光渲染模式：**游戏本来就是 PerVertex**，没有油水

### 4.3 历史上被证伪、不要再试
- 所有 `FindObjects*` / `GetComponent*` / `Resources.FindObjectsOfTypeAll` / `FrameTimingManager` /
  `Screen.currentResolution` / `QualitySettings.names` → 运行时 `MissingMethodException`
- `Camera.allCameras` / `Camera.GetAllCameras` 被裁（`allCamerasCount` 能读，数组取不出来）；
  `Camera.current` 在 `Update` 里恒为 null → 必须用渲染钩子
- `QualitySettings` 纹理精度系列（`masterTextureLimit` / `globalTextureMipmapLimit` /
  `anisotropicFiltering` / `streamingMipmaps*`）→ dump.cs 里 0 命中
- `GUI.DrawTexture` / `HorizontalSlider` / `Toggle` / 输入框 → 被裁，面板只能用 `Label` / `Box` / `Button`
- `V.GameSettings.UseReflection` / `UseDepthOfField` → **死开关**（dump.cs 里只有字段、属性、和一个只用于日志的匿名类型，没有任何渲染消费方）

---

## 5. 关键内存偏移（来自 Il2CppDumper 的 dump.cs，不是猜的）

`UniversalRenderPipelineAsset`
`0x40` rendererDataList · `0x48` defaultRendererIndex · `0x4C` requireDepth · `0x4D` requireOpaque ·
`0x50` opaqueDownsampling · `0x55` HDR · `0x5C` MSAA · `0x60` renderScale · `0x64` upscalingFilter ·
`0x70` LODCrossFade · `0x78` ShEvalMode · `0x7C` mainLightMode · `0x80` mainShadows · `0x84` mainShadowRes ·
`0x88` addLightsMode · `0x8C` addLightsPerObject · `0x90` addLightShadows · `0x94` addLightShadowRes ·
`0xA4/0xA5` reflectionProbe · `0xA8` shadowDistance · `0xAC` shadowCascade · `0xD4` softShadows ·
`0xE0/0xE4` cookies · `0xE8` SRPBatcher · `0xEB` lightCookies · `0xEC` lightLayers

`UniversalRendererData`
`0x18` **isInvalidated**（写 1 触发 renderer 重建）· `0x28` rendererFeatures · `0x40` postProcessData ·
`0x5C/0x60` layerMask · `0x70` shadowTransparent · `0x74` **renderingMode** · `0x78` depthPriming ·
`0x7C` copyDepth · `0x84` intermediateTexture

`UniversalAdditionalCameraData`
`0x20` renderShadows · `0x24/0x28` depth/opaque option · `0x2C` cameraType · `0x4C` **renderPostProcessing** ·
`0x50` antialiasing · `0x88/0x89` requiresDepth/Color

---

## 6. 用法

### 面板
游戏内 **F8** 显示/隐藏（默认中文，找不到中文字体自动英文）。

### 管道（推荐，可脚本化）
```
BepInEx\plugins> pipes\P.exe GET_PARAMS
rendermode=0        # 0=Forward 1=Deferred 2=Forward+  -1=不改
scale=100           # URP 内部渲染比例
vsync=0
bench 8             # 采样 8 秒，只统计 >=18ms 的真实场景帧
benchresult
sweep rendermode 2 0 8 5    # 自动 ABAB 对比 Forward+ vs Forward
dumpassets
```

### 配置文件
`BepInEx\config\com.perf.frontiertale.cfg`。默认值即推荐值：Forward、vsync 关、1366×768、渲染比例 100%。

---

## 7. 构建与部署

```powershell
cd E:\Games\FrontierTale\bepinex-model\work\FrontierTalePerformanceMod
dotnet build -c Release
Copy-Item .\bin\Release\net6.0\FrontierTalePerformanceMod.dll `
          E:\Games\FrontierTale\BepInEx\plugins\FrontierTalePerformanceMod.dll -Force
```
依赖在 `Libs\`（BepInEx.Core / BepInEx.Unity.IL2CPP / Il2CppInterop.* / 0Harmony / UnityEngine.* / URP）。

辅助脚本（仓库同级的 `work\` 目录）：
- `deploy.ps1` 构建+部署+启动（构建失败会拒绝部署）
- `resume.ps1` 自动点掉"上次异常退出"提示 + 点"继续游戏"
- `bench.ps1` 单段采样
- `sweepall.ps1` 全套 A/B

---

## 8. 已知问题 / 风险

- **`postProcessData = null` 会让游戏卡死**（配合 renderer 重建），已从代码里移除，不要加回来。
- renderer 重建有 2 秒冷却；连续快速切换 `rendermode` 会排队，不会立刻生效。
- 采样必须过滤掉标题/主菜单（vsync 钉在 16.67ms），`bench`/`sweep` 已内置 `>=18ms` 门槛。
- 游戏自己会在切场景时重设 vsync，插件每帧在渲染钩子里压回 0。
- 未修改 `GameAssembly.dll`（只读分析）。

---

## 9. 下一步可做

1. 在**最卡的场景**（密林 / 地牢 / 大战场）做一组长窗口 A/B，确认 Forward 的收益上限；
2. 若仍达不到 30fps，唯一剩下的杠杆是降低 URP 内部渲染比例（会糊 UI，需要单独决定）；
3. 用 IDA 反编译 URP Forward+ 路径，确认多出来的开销具体在哪几个 pass（本轮未做，因为 Forward 已经解决了）。
