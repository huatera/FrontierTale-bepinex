using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace FrontierTalePerf
{
    [BepInPlugin(GUID, "FrontierTale Performance Mod", "6.0.0")]
    public class Plugin : BasePlugin
    {
        public const string GUID = "com.perf.frontiertale";
        internal static new ManualLogSource Log = null!;
        internal static Plugin Instance = null!;
        internal static Type? GameSettingsType;

        // ---------------- config ----------------
        internal static ConfigEntry<int> CfgLanguage = null!;
        internal static ConfigEntry<bool> CfgEnable = null!;

        internal static ConfigEntry<int> CfgRenderScale = null!;
        internal static ConfigEntry<int> CfgShaderLod = null!;
        internal static ConfigEntry<bool> CfgHDR = null!;
        internal static ConfigEntry<bool> CfgMSAA = null!;
        internal static ConfigEntry<bool> CfgDepth = null!;
        internal static ConfigEntry<bool> CfgOpaque = null!;
        internal static ConfigEntry<int> CfgResolutionIndex = null!;
        internal static ConfigEntry<bool> CfgKeepResolution = null!;

        internal static ConfigEntry<bool> CfgFeatures = null!;
        internal static ConfigEntry<bool> CfgShadows = null!;
        internal static ConfigEntry<int> CfgShadowDist = null!;
        internal static ConfigEntry<int> CfgShadowRes = null!;
        internal static ConfigEntry<int> CfgAddLights = null!;

        // new levers: -1 = do not touch (game default), 0/1/2 = force
        internal static ConfigEntry<int> CfgRendererMode = null!;   // UniversalRendererData 0x74
        internal static ConfigEntry<int> CfgShEval = null!;         // asset 0x78
        internal static ConfigEntry<int> CfgMainLightMode = null!;  // asset 0x7C
        internal static ConfigEntry<int> CfgAddLightMode = null!;   // asset 0x88
        internal static ConfigEntry<int> CfgPostFx = null!;         // 0 = null out postProcessData, 1 = restore
        internal static ConfigEntry<int> CfgLodFade = null!;        // asset 0x70
        internal static ConfigEntry<int> CfgOpaqueDown = null!;     // asset 0x50
        internal static ConfigEntry<int> CfgReflProbe = null!;      // asset 0xA4/0xA5
        internal static ConfigEntry<int> CfgCookies = null!;        // asset 0xEB
        internal static ConfigEntry<int> CfgVSync = null!;          // QualitySettings.vSyncCount: -1 keep, 0 off, 1 on
        internal static ConfigEntry<int> CfgCamTweaks = null!;      // 0 = apply camera-level off
        internal static ConfigEntry<int> CfgFarClip = null!;        // percent, 100 = keep

        internal static ConfigEntry<bool> CfgShowPanel = null!;

        // ---------------- URP asset offsets (from dump.cs) ----------------
        private const int A_RendererDataList = 0x40;
        private const int A_DefaultRendererIndex = 0x48;
        private const int A_RequireDepthTexture = 0x4C;
        private const int A_RequireOpaqueTexture = 0x4D;
        private const int A_OpaqueDownsampling = 0x50;
        private const int A_SupportsHDR = 0x55;
        private const int A_HDRPrecision = 0x58;
        private const int A_MSAA = 0x5C;
        private const int A_RenderScale = 0x60;
        private const int A_UpscalingFilter = 0x64;
        private const int A_EnableLODCrossFade = 0x70;
        private const int A_ShEvalMode = 0x78;
        private const int A_MainLightRenderingMode = 0x7C;
        private const int A_MainLightShadowsSupported = 0x80;
        private const int A_MainLightShadowmapResolution = 0x84;
        private const int A_AdditionalLightsRenderingMode = 0x88;
        private const int A_AdditionalLightsPerObjectLimit = 0x8C;
        private const int A_AdditionalLightShadowsSupported = 0x90;
        private const int A_AdditionalLightsShadowmapResolution = 0x94;
        private const int A_ReflectionProbeBlending = 0xA4;
        private const int A_ReflectionProbeBoxProjection = 0xA5;
        private const int A_ShadowDistance = 0xA8;
        private const int A_ShadowCascadeCount = 0xAC;
        private const int A_SoftShadowsSupported = 0xD4;
        private const int A_CookieResolution = 0xE0;
        private const int A_CookieFormat = 0xE4;
        private const int A_UseSRPBatcher = 0xE8;
        private const int A_SupportsDynamicBatching = 0xE9;
        private const int A_SupportsLightCookies = 0xEB;
        private const int A_SupportsLightLayers = 0xEC;

        // ---------------- UniversalRendererData offsets ----------------
        private const int D_RendererFeatures = 0x28;
        private const int D_PostProcessData = 0x40;
        private const int D_OpaqueLayerMask = 0x5C;
        private const int D_TransparentLayerMask = 0x60;
        private const int D_ShadowTransparentReceive = 0x70;
        private const int D_RenderingMode = 0x74;
        private const int D_DepthPrimingMode = 0x78;
        private const int D_CopyDepthMode = 0x7C;
        private const int D_AccurateGbufferNormals = 0x80;
        private const int D_IntermediateTextureMode = 0x84;

        // ---------------- UniversalAdditionalCameraData offsets ----------------
        private const int C_RenderShadows = 0x20;
        private const int C_RequiresDepthOption = 0x24;
        private const int C_RequiresOpaqueOption = 0x28;
        private const int C_CameraType = 0x2C;
        private const int C_RenderPostProcessing = 0x4C;
        private const int C_Antialiasing = 0x50;
        private const int C_AntialiasingQuality = 0x54;
        private const int C_RequiresDepthTexture = 0x88;
        private const int C_RequiresColorTexture = 0x89;

        internal static bool UrpPatched = false;
        internal static int FeatureCount = 0, FeatureOff = 0;
        internal static bool ResTablePatched = false;
        internal static float LastFpsVal = 0f;

        internal static string CamStatus = "not tried";
        internal static string BenchText = "";
        internal static string SweepText = "";
        internal static PerfRunner? Runner = null;
        internal static readonly List<Camera> CamPool = new();
        private static readonly HashSet<IntPtr> CamPoolPtrs = new();

        private static readonly Dictionary<string, int> OrigInt = new();
        private static readonly Dictionary<IntPtr, IntPtr> OrigPostFx = new();
        private static readonly HashSet<IntPtr> _pendingInvalidate = new();
        private static DateTime _lastInvalidate = DateTime.MinValue;
        private static readonly Dictionary<IntPtr, float> OrigFarClip = new();
        private static MethodInfo? _getCamData;
        private static int _camTries = 0;
        private static bool _forceProbeOnce = false;

        internal static string CamProbeNow()
        {
            _forceProbeOnce = true;
            ApplyCameraTweaks();
            return CamStatus;
        }

        private static Thread? _pipeThread;
        private static volatile bool _pipeRunning = false;
        public const string PipeName = "FrontierTalePerf";

        public override void Load()
        {
            Log = base.Log;
            Instance = this;
            Log.LogInfo("==============================================");
            Log.LogInfo(" FrontierTale Performance Mod 6.0.0 (Forward renderer + diagnostics)");
            Log.LogInfo("==============================================");

            CfgLanguage = Config.Bind("0-General", "Language", 0, "0 = Auto (Chinese if a CJK font loads), 1 = Force Chinese, 2 = Force English.");
            CfgEnable = Config.Bind("0-General", "Enabled", true, "Master switch for all patches.");

            CfgRenderScale = Config.Bind("1-Render", "RenderScalePercent", 100, "URP internal render scale 20-200. 100 = native (UI stays sharp).");
            CfgShaderLod = Config.Bind("1-Render", "ShaderLOD", 100, "Shader.globalMaximumLOD. Game shaders are LOD<=100; 50 turns everything PINK.");
            CfgHDR = Config.Bind("1-Render", "HDR", false, "Enable HDR.");
            CfgMSAA = Config.Bind("1-Render", "MSAA", false, "Enable 4x MSAA.");
            CfgDepth = Config.Bind("1-Render", "DepthTexture", false, "Enable full-screen depth texture.");
            CfgOpaque = Config.Bind("1-Render", "OpaqueTexture", false, "Enable full-screen opaque texture copy.");
            CfgResolutionIndex = Config.Bind("1-Render", "ResolutionIndex", 0, "0=1366x768 1=1024x576 2=819x460 3=683x384 4=640x360.");
            CfgKeepResolution = Config.Bind("1-Render", "KeepResolution", true, "Re-apply the chosen resolution every second (the game restores its own saved resolution otherwise).");

            CfgRendererMode = Config.Bind("2-Pipeline", "RendererMode", 0, "-1 keep, 0 Forward (RECOMMENDED - measured ~2x faster on this GPU), 1 Deferred, 2 ForwardPlus (game default).");
            CfgPostFx = Config.Bind("2-Pipeline", "PostProcessing", -1, "-1 keep, 0 = null postProcessData (kills all post FX), 1 = force restore.");
            CfgShEval = Config.Bind("2-Pipeline", "ShEvalMode", -1, "-1 keep, 0 Auto, 1 PerVertex, 2 PerPixel.");
            CfgMainLightMode = Config.Bind("2-Pipeline", "MainLightMode", -1, "-1 keep, 0 Disabled, 1 PerVertex, 2 PerPixel.");
            CfgAddLightMode = Config.Bind("2-Pipeline", "AdditionalLightsMode", -1, "-1 keep, 0 Disabled, 1 PerVertex, 2 PerPixel.");
            CfgLodFade = Config.Bind("2-Pipeline", "LODCrossFade", -1, "-1 keep, 0 off, 1 on.");
            CfgOpaqueDown = Config.Bind("2-Pipeline", "OpaqueDownsampling", -1, "-1 keep, 0 none, 1 2x, 2 4x.");
            CfgReflProbe = Config.Bind("2-Pipeline", "ReflectionProbes", -1, "-1 keep, 0 = disable blending + box projection.");
            CfgCookies = Config.Bind("2-Pipeline", "LightCookies", -1, "-1 keep, 0 off, 1 on.");
            CfgVSync = Config.Bind("2-Pipeline", "VSync", 0, "QualitySettings.vSyncCount: -1 keep, 0 off (recommended), 1 on. vsync quantizes frame time to 16.7ms steps and hides real gains.");

            CfgFeatures = Config.Bind("3-PostFX", "RendererFeatures", false, "Enable all ScriptableRendererFeatures (post FX chain).");

            CfgShadows = Config.Bind("4-Shadows", "Shadows", false, "Main + additional + soft shadows.");
            CfgShadowDist = Config.Bind("4-Shadows", "ShadowDistance", 25, "Shadow distance, game default 180. Range 0-300.");
            CfgShadowRes = Config.Bind("4-Shadows", "ShadowResolution", 256, "Shadow map size, game default 2048. 256/512/1024/2048.");
            CfgAddLights = Config.Bind("4-Shadows", "AdditionalLightsPerObject", 0, "Per-object additional lights, game default 8. Range 0-8.");

            CfgCamTweaks = Config.Bind("5-Camera", "CameraTweaks", -1, "-1 keep, 0 = disable camera post-processing / shadows / AA.");
            CfgFarClip = Config.Bind("5-Camera", "FarClipPercent", 100, "Camera far clip percentage. 100 = keep, lower = cull distant geometry.");

            CfgShowPanel = Config.Bind("9-UI", "ShowPanel", true, "Show the tuning panel (F8 toggles).");

            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { var t = a.GetType("V.GameSettings", false); if (t != null) { GameSettingsType = t; break; } } catch { }
            }

            Clamp();
            Log.LogInfo("[Config] scale=" + CfgRenderScale.Value + " lod=" + CfgShaderLod.Value + " fpmode=" + CfgRendererMode.Value + " sheval=" + CfgShEval.Value + " addmode=" + CfgAddLightMode.Value + " postfx=" + CfgPostFx.Value + " cam=" + CfgCamTweaks.Value + " far=" + CfgFarClip.Value + " lang=" + CfgLanguage.Value);

            try { ClassInjector.RegisterTypeInIl2Cpp<PerfRunner>(); }
            catch (Exception e) { Log.LogWarning("[Runner] Register failed: " + e.Message); }

            ApplyAll();

            try
            {
                var go = new GameObject("FrontierTalePerfRunner");
                go.hideFlags = HideFlags.HideAndDontSave;
                GameObject.DontDestroyOnLoad(go);
                Runner = go.AddComponent<PerfRunner>();
                Log.LogInfo("[Runner] installed");
            }
            catch (Exception e) { Log.LogWarning("[Runner] install failed: " + e.Message); }

            StartPipe();

            try
            {
                var harmony = new HarmonyLib.Harmony(GUID);
                UrpCameraHook.Install(harmony);
            }
            catch (Exception e) { Log.LogWarning("[Hook] setup failed: " + e.GetType().Name + ": " + e.Message); }
        }

        private static void Clamp()
        {
            if (CfgRenderScale.Value < 20) CfgRenderScale.Value = 20;
            if (CfgRenderScale.Value > 200) CfgRenderScale.Value = 200;
            if (CfgShaderLod.Value < 0) CfgShaderLod.Value = 0;
            if (CfgShaderLod.Value > 1000) CfgShaderLod.Value = 1000;
            if (CfgShadowDist.Value < 0) CfgShadowDist.Value = 0;
            if (CfgShadowDist.Value > 300) CfgShadowDist.Value = 300;
            if (CfgAddLights.Value < 0) CfgAddLights.Value = 0;
            if (CfgAddLights.Value > 8) CfgAddLights.Value = 8;
            if (CfgShadowRes.Value != 256 && CfgShadowRes.Value != 512 && CfgShadowRes.Value != 1024 && CfgShadowRes.Value != 2048) CfgShadowRes.Value = 256;
            if (CfgResolutionIndex.Value < 0) CfgResolutionIndex.Value = 0;
            if (CfgResolutionIndex.Value > 4) CfgResolutionIndex.Value = 4;
            if (CfgLanguage.Value < 0 || CfgLanguage.Value > 2) CfgLanguage.Value = 0;
            if (CfgFarClip.Value < 20) CfgFarClip.Value = 20;
            if (CfgFarClip.Value > 100) CfgFarClip.Value = 100;
            CfgRendererMode.Value = ClampEnum(CfgRendererMode.Value, 2);
            CfgShEval.Value = ClampEnum(CfgShEval.Value, 2);
            CfgMainLightMode.Value = ClampEnum(CfgMainLightMode.Value, 2);
            CfgAddLightMode.Value = ClampEnum(CfgAddLightMode.Value, 2);
            CfgPostFx.Value = ClampEnum(CfgPostFx.Value, 1);
            CfgLodFade.Value = ClampEnum(CfgLodFade.Value, 1);
            CfgOpaqueDown.Value = ClampEnum(CfgOpaqueDown.Value, 2);
            CfgReflProbe.Value = ClampEnum(CfgReflProbe.Value, 1);
            CfgCookies.Value = ClampEnum(CfgCookies.Value, 1);
            CfgVSync.Value = ClampEnum(CfgVSync.Value, 1);
            CfgCamTweaks.Value = ClampEnum(CfgCamTweaks.Value, 0);
        }

        private static int ClampEnum(int v, int max) { return v < -1 ? -1 : (v > max ? max : v); }

        // ====================== pipe ======================
        private static void StartPipe()
        {
            try
            {
                _pipeRunning = true;
                _pipeThread = new Thread(PipeLoop) { IsBackground = true, Name = "FrontierTalePerfPipe" };
                _pipeThread.Start();
                Log.LogInfo("[Pipe] listening on \\.\\pipe\\" + PipeName);
            }
            catch (Exception e) { Log.LogWarning("[Pipe] start failed: " + e.Message); }
        }

        private static void PipeLoop()
        {
            while (_pipeRunning)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None);
                    server.WaitForConnection();
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    using var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true };
                    string? line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        writer.WriteLine(HandleCommand(line.Trim()));
                    }
                }
                catch (Exception e)
                {
                    if (_pipeRunning) { try { Log.LogWarning("[Pipe] " + e.Message); } catch { } Thread.Sleep(1000); }
                }
            }
        }

        // ====================== commands ======================
        internal static void DoAction(int a)
        {
            switch (a)
            {
                case 1: CfgRenderScale.Value = Math.Max(20, CfgRenderScale.Value - 10); break;
                case 2: CfgRenderScale.Value = Math.Min(200, CfgRenderScale.Value + 10); break;
                case 3: CfgShadowDist.Value = Math.Max(0, CfgShadowDist.Value - 10); break;
                case 4: CfgShadowDist.Value = Math.Min(300, CfgShadowDist.Value + 10); break;
                case 5: CfgShadowRes.Value = CfgShadowRes.Value <= 256 ? 256 : CfgShadowRes.Value <= 512 ? 256 : CfgShadowRes.Value <= 1024 ? 512 : 1024; break;
                case 6: CfgShadowRes.Value = CfgShadowRes.Value >= 2048 ? 2048 : CfgShadowRes.Value >= 1024 ? 2048 : CfgShadowRes.Value >= 512 ? 1024 : 512; break;
                case 7: CfgShadows.Value = !CfgShadows.Value; break;
                case 8: CfgHDR.Value = !CfgHDR.Value; break;
                case 9: CfgMSAA.Value = !CfgMSAA.Value; break;
                case 10: CfgDepth.Value = !CfgDepth.Value; break;
                case 11: CfgOpaque.Value = !CfgOpaque.Value; break;
                case 12: CfgFeatures.Value = !CfgFeatures.Value; break;
                case 13: CfgAddLights.Value = (CfgAddLights.Value + 1) % 9; break;
                case 14: CfgEnable.Value = !CfgEnable.Value; break;
                case 15: CfgRenderScale.Value = 100; break;
                case 16: CfgResolutionIndex.Value = Math.Max(0, CfgResolutionIndex.Value - 1); break;
                case 17: CfgResolutionIndex.Value = Math.Min(4, CfgResolutionIndex.Value + 1); break;
                case 18: CfgResolutionIndex.Value = 0; break;
                case 19: CfgKeepResolution.Value = !CfgKeepResolution.Value; break;
                case 20: CfgShaderLod.Value = Math.Max(0, CfgShaderLod.Value - 25); break;
                case 21: CfgShaderLod.Value = Math.Min(1000, CfgShaderLod.Value + 25); break;
                case 22: CfgLanguage.Value = (CfgLanguage.Value + 1) % 3; break;
                // diagnostic levers
                case 30: CfgPostFx.Value = Cycle(CfgPostFx.Value, 1); break;
                case 31: CfgRendererMode.Value = Cycle(CfgRendererMode.Value, 2); break;
                case 32: CfgShEval.Value = Cycle(CfgShEval.Value, 2); break;
                case 33: CfgMainLightMode.Value = Cycle(CfgMainLightMode.Value, 2); break;
                case 34: CfgAddLightMode.Value = Cycle(CfgAddLightMode.Value, 2); break;
                case 35: CfgCamTweaks.Value = Cycle(CfgCamTweaks.Value, 0); break;
                case 36: CfgFarClip.Value = Math.Max(20, CfgFarClip.Value - 10); break;
                case 37: CfgFarClip.Value = Math.Min(100, CfgFarClip.Value + 10); break;
                case 38: BenchStart(15); break;
                case 39: DumpAll("panel"); break;
                default: return;
            }
            Clamp();
            ApplyAll();
            Log.LogInfo("[Panel] " + Status());
        }

        private static int Cycle(int v, int max) { return v >= max ? -1 : v + 1; }

        internal static string HandleCommand(string cmd)
        {
            try
            {
                if (cmd.Length == 0) return "ERR empty";
                if (cmd.Equals("GET_PARAMS", StringComparison.OrdinalIgnoreCase)) return StatusJson();

                var eq = cmd.Split('=', 2);
                if (eq.Length == 2) return ApplyKeyValue(eq[0].Trim(), eq[1].Trim());

                var parts = cmd.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                string op = parts[0].ToLowerInvariant();
                string arg = parts.Length > 1 ? parts[1].Trim() : "";

                switch (op)
                {
                    case "get": return Status();
                    case "json": return StatusJson();
                    case "apply": ApplyAll(); return "OK\n" + Status();
                    case "dump": case "dumpassets": DumpAll("pipe"); return "OK dumped to log";
                    case "cam": return CamStatus;
                    case "camprobe": case "probe": return CamProbeNow();
                    case "bench":
                        if (!int.TryParse(arg, out int bs)) bs = 15;
                        BenchStart(bs); return "OK bench " + bs + "s";
                    case "benchresult": return BenchText.Length == 0 ? "ERR no result yet" : BenchText;
                    case "sweep": return StartSweepCmd(arg);
                    case "sweepresult": return SweepText.Length == 0 ? "ERR no result yet" : SweepText;
                    case "help":
                        return "GET_PARAMS|get|json|apply|dump|dumpassets|cam|bench=N|benchresult|" +
                               "scale=N|shaderlod=N|shadowdist=N|shadowres=N|addlights=N|resolution=0-4|keepres=0/1|language=0/1/2|" +
                               "shadows=0/1|hdr=0/1|msaa=0/1|depth=0/1|opaque=0/1|features=0/1|enabled=0/1|panel=0/1|" +
                               "rendermode=-1..2|sheval=-1..2|mainlight=-1..2|addlightmode=-1..2|postfx=-1/0/1|lodfade=-1/0/1|" +
                               "opaquedown=-1..2|reflprobe=-1/0/1|cookies=-1/0/1|cam=-1/0|farclip=20-100";
                    case "quit": _pipeRunning = false; return "OK bye";
                }

                if (arg.Length > 0) return ApplyKeyValue(op, arg);
                return "ERR unknown";
            }
            catch (Exception e) { return "ERR " + e.Message; }
        }

        internal static string ApplyKeyValue(string k, string v)
        {
            k = k.ToLowerInvariant();
            bool b = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase);
            int iv;
            bool hasInt = int.TryParse(v, out iv);

            switch (k)
            {
                case "scale": case "renderscale":
                    if (!hasInt) return "ERR int"; CfgRenderScale.Value = Math.Max(20, Math.Min(200, iv)); break;
                case "shaderlod": case "lod":
                    if (!hasInt) return "ERR int"; CfgShaderLod.Value = Math.Max(0, Math.Min(1000, iv)); break;
                case "shadowdist": case "shadowdistance":
                    if (!hasInt) return "ERR int"; CfgShadowDist.Value = Math.Max(0, Math.Min(300, iv)); break;
                case "shadowres": case "shadowresolution":
                    if (!hasInt) return "ERR int";
                    CfgShadowRes.Value = iv <= 256 ? 256 : iv <= 512 ? 512 : iv <= 1024 ? 1024 : 2048; break;
                case "addlights":
                    if (!hasInt) return "ERR int"; CfgAddLights.Value = Math.Max(0, Math.Min(8, iv)); break;
                case "resolution": case "res":
                    if (!hasInt) return "ERR 0-4"; CfgResolutionIndex.Value = Math.Max(0, Math.Min(4, iv)); break;
                case "language": case "lang":
                    if (!hasInt) return "ERR 0/1/2"; CfgLanguage.Value = Math.Max(0, Math.Min(2, iv)); break;
                case "rendermode": case "fpmode":
                    if (!hasInt) return "ERR -1..2"; CfgRendererMode.Value = Math.Max(-1, Math.Min(2, iv)); break;
                case "sheval":
                    if (!hasInt) return "ERR -1..2"; CfgShEval.Value = Math.Max(-1, Math.Min(2, iv)); break;
                case "mainlight":
                    if (!hasInt) return "ERR -1..2"; CfgMainLightMode.Value = Math.Max(-1, Math.Min(2, iv)); break;
                case "addlightmode":
                    if (!hasInt) return "ERR -1..2"; CfgAddLightMode.Value = Math.Max(-1, Math.Min(2, iv)); break;
                case "postfx":
                    if (!hasInt) return "ERR -1/0/1"; CfgPostFx.Value = Math.Max(-1, Math.Min(1, iv)); break;
                case "lodfade":
                    if (!hasInt) return "ERR -1/0/1"; CfgLodFade.Value = Math.Max(-1, Math.Min(1, iv)); break;
                case "opaquedown":
                    if (!hasInt) return "ERR -1..2"; CfgOpaqueDown.Value = Math.Max(-1, Math.Min(2, iv)); break;
                case "reflprobe":
                    if (!hasInt) return "ERR -1/0/1"; CfgReflProbe.Value = Math.Max(-1, Math.Min(1, iv)); break;
                case "cookies":
                    if (!hasInt) return "ERR -1/0/1"; CfgCookies.Value = Math.Max(-1, Math.Min(1, iv)); break;
                case "vsync":
                    if (!hasInt) return "ERR -1/0/1"; CfgVSync.Value = Math.Max(-1, Math.Min(1, iv)); break;
                case "targetfps": case "tfps":
                    if (!hasInt) return "ERR int"; SetTargetFps(iv); return "OK targetFrameRate=" + TargetFpsNow;
                case "cam":
                    if (!hasInt) return "ERR -1/0"; CfgCamTweaks.Value = Math.Max(-1, Math.Min(0, iv)); break;
                case "farclip":
                    if (!hasInt) return "ERR 20-100"; CfgFarClip.Value = Math.Max(20, Math.Min(100, iv)); break;
                case "keepres": CfgKeepResolution.Value = b; break;
                case "shadows": CfgShadows.Value = b; break;
                case "hdr": CfgHDR.Value = b; break;
                case "msaa": CfgMSAA.Value = b; break;
                case "depth": CfgDepth.Value = b; break;
                case "opaque": CfgOpaque.Value = b; break;
                case "features": CfgFeatures.Value = b; break;
                case "enabled": CfgEnable.Value = b; break;
                case "panel": CfgShowPanel.Value = b; break;
                default: return "ERR unknown key " + k;
            }
            Clamp();
            ApplyAll();
            return StatusJson();
        }

        internal static string StatusJson()
        {
            Func<bool, int> B = x => x ? 1 : 0;
            return "{" +
                "\"scale\":" + CfgRenderScale.Value +
                ",\"shaderLod\":" + CfgShaderLod.Value +
                ",\"resolution\":" + CfgResolutionIndex.Value +
                ",\"keepRes\":" + B(CfgKeepResolution.Value) +
                ",\"language\":" + CfgLanguage.Value +
                ",\"shadowDist\":" + CfgShadowDist.Value +
                ",\"shadowRes\":" + CfgShadowRes.Value +
                ",\"addLights\":" + CfgAddLights.Value +
                ",\"shadows\":" + B(CfgShadows.Value) +
                ",\"hdr\":" + B(CfgHDR.Value) +
                ",\"msaa\":" + B(CfgMSAA.Value) +
                ",\"depth\":" + B(CfgDepth.Value) +
                ",\"opaque\":" + B(CfgOpaque.Value) +
                ",\"features\":" + B(CfgFeatures.Value) +
                ",\"enabled\":" + B(CfgEnable.Value) +
                ",\"rendererMode\":" + CfgRendererMode.Value +
                ",\"shEval\":" + CfgShEval.Value +
                ",\"mainLight\":" + CfgMainLightMode.Value +
                ",\"addLightMode\":" + CfgAddLightMode.Value +
                ",\"postFx\":" + CfgPostFx.Value +
                ",\"lodFade\":" + CfgLodFade.Value +
                ",\"opaqueDown\":" + CfgOpaqueDown.Value +
                ",\"reflProbe\":" + CfgReflProbe.Value +
                ",\"cookies\":" + CfgCookies.Value +
                ",\"camTweaks\":" + CfgCamTweaks.Value +
                ",\"farClip\":" + CfgFarClip.Value +
                ",\"featOff\":" + FeatureOff + ",\"featTotal\":" + FeatureCount +
                ",\"fps\":" + LastFpsVal.ToString("F1", CultureInfo.InvariantCulture) +
                ",\"focused\":" + (AppFocused ? 1 : 0) +
                ",\"vsync\":" + CfgVSync.Value +
                ",\"vsyncNow\":" + VSyncNow +
                ",\"targetFps\":" + TargetFpsNow +
                ",\"camCount\":" + CamPool.Count +
                ",\"width\":" + SafeW() + ",\"height\":" + SafeH() +
                ",\"bench\":\"" + BenchText.Replace("\"", "'") + "\"" +
                "}";
        }

        internal static string Status()
        {
            var sb = new StringBuilder();
            sb.Append("scale=").Append(CfgRenderScale.Value);
            sb.Append(" lod=").Append(CfgShaderLod.Value);
            sb.Append(" fpmode=").Append(CfgRendererMode.Value);
            sb.Append(" sheval=").Append(CfgShEval.Value);
            sb.Append(" mainlight=").Append(CfgMainLightMode.Value);
            sb.Append(" addmode=").Append(CfgAddLightMode.Value);
            sb.Append(" postfx=").Append(CfgPostFx.Value);
            sb.Append(" lodfade=").Append(CfgLodFade.Value);
            sb.Append(" opaquedown=").Append(CfgOpaqueDown.Value);
            sb.Append(" reflprobe=").Append(CfgReflProbe.Value);
            sb.Append(" cookies=").Append(CfgCookies.Value);
            sb.Append(" cam=").Append(CfgCamTweaks.Value);
            sb.Append(" far=").Append(CfgFarClip.Value);
            sb.Append(" shadows=").Append(CfgShadows.Value ? 1 : 0);
            sb.Append(" dist=").Append(CfgShadowDist.Value);
            sb.Append(" res=").Append(CfgShadowRes.Value);
            sb.Append(" lights=").Append(CfgAddLights.Value);
            sb.Append(" fps=").Append(LastFpsVal.ToString("F1"));
            return sb.ToString();
        }

        private static int SafeW() { try { return UnityEngine.Screen.width; } catch { return 0; } }
        private static int SafeH() { try { return UnityEngine.Screen.height; } catch { return 0; } }

        // ====================== memory helpers ======================
        internal static IntPtr GetPtr(object obj)
        {
            try
            {
                var t = obj.GetType();
                while (t != null)
                {
                    var p = t.GetProperty("Pointer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (p != null) return (IntPtr)p.GetValue(obj, null);
                    t = t.BaseType;
                }
            }
            catch { }
            return IntPtr.Zero;
        }

        internal static string ReadCStr(IntPtr p)
        {
            var sb = new StringBuilder(96);
            try
            {
                for (int i = 0; i < 160; i++)
                {
                    byte b = Marshal.ReadByte(p + i);
                    if (b == 0) break;
                    sb.Append((char)b);
                }
            }
            catch { }
            return sb.ToString();
        }

        internal static string ClassName(IntPtr objPtr)
        {
            try
            {
                if (objPtr == IntPtr.Zero) return "null";
                IntPtr klass = Marshal.ReadIntPtr(objPtr);
                if (klass == IntPtr.Zero) return "?";
                string ns = ReadCStr(Marshal.ReadIntPtr(klass + 0x18));
                string name = ReadCStr(Marshal.ReadIntPtr(klass + 0x10));
                return ns.Length > 0 ? ns + "." + name : name;
            }
            catch { return "?"; }
        }

        internal static class Mem
        {
            public static byte B(IntPtr p, int o) { try { return p == IntPtr.Zero ? (byte)0 : Marshal.ReadByte(p + o); } catch { return 0; } }
            public static int I(IntPtr p, int o) { try { return p == IntPtr.Zero ? 0 : Marshal.ReadInt32(p + o); } catch { return 0; } }
            public static float F(IntPtr p, int o) { return BitConverter.Int32BitsToSingle(I(p, o)); }
            public static IntPtr P(IntPtr p, int o) { try { return p == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(p + o); } catch { return IntPtr.Zero; } }
            public static void WB(IntPtr p, int o, byte v) { try { if (p != IntPtr.Zero) Marshal.WriteByte(p + o, v); } catch { } }
            public static void WI(IntPtr p, int o, int v) { try { if (p != IntPtr.Zero) Marshal.WriteInt32(p + o, v); } catch { } }
            public static void WF(IntPtr p, int o, float v) { WI(p, o, BitConverter.SingleToInt32Bits(v)); }
            public static void WP(IntPtr p, int o, IntPtr v) { try { if (p != IntPtr.Zero) Marshal.WriteIntPtr(p + o, v); } catch { } }
        }

        // ====================== resolution ======================
        internal static readonly int[,] NewRes = new int[,] { { 1366, 768 }, { 1024, 576 }, { 819, 460 }, { 683, 384 }, { 640, 360 } };

        internal static void ApplyResolution()
        {
            int idx = Math.Max(0, Math.Min(4, CfgResolutionIndex.Value));
            int w = NewRes[idx, 0];
            int h = NewRes[idx, 1];
            try
            {
                if (Screen.width != w || Screen.height != h) Screen.SetResolution(w, h, Screen.fullScreenMode);
            }
            catch { }

            if (GameSettingsType != null)
            {
                try
                {
                    var p = GameSettingsType.GetProperty("ScreenResolution", BindingFlags.Public | BindingFlags.Static);
                    if (p != null && p.CanWrite)
                    {
                        object? cur = null;
                        try { cur = p.GetValue(null, null); } catch { }
                        if (cur == null || Convert.ToInt32(cur) != idx) p.SetValue(null, idx, null);
                    }
                }
                catch { }
            }
        }

        internal static void RewriteResolutionTable()
        {
            if (GameSettingsType == null) return;
            try
            {
                var prop = GameSettingsType.GetProperty("DisplaySettingResolutionValues", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (prop == null) return;
                object? arr = prop.GetValue(null, null);
                if (arr == null) return;
                IntPtr ap = GetPtr(arr);
                if (ap == IntPtr.Zero) return;
                int len = Marshal.ReadInt32(ap + 0x18);
                if (len <= 0 || len > 16) return;
                for (int i = 0; i < len && i < 5; i++)
                {
                    Marshal.WriteInt32(ap + 0x20 + i * 8, NewRes[i, 0]);
                    Marshal.WriteInt32(ap + 0x20 + i * 8 + 4, NewRes[i, 1]);
                }
                if (!ResTablePatched) { ResTablePatched = true; Log.LogInfo("[ResTable] rewritten"); }
            }
            catch { }
        }

        // ====================== apply ======================
        internal static void ApplyAll()
        {
            RewriteResolutionTable();
            ApplyResolution();
            ApplyUrp();
            ApplyShaderLod();
            ApplyCameraTweaks();
            ApplyVSync();
        }

        internal static void ApplyShaderLod()
        {
            try { UnityEngine.Shader.globalMaximumLOD = Math.Max(0, Math.Min(1000, CfgShaderLod.Value)); }
            catch { }
        }

        private static bool WriteCfgInt(ConfigEntry<int> e, IntPtr p, int off, string key)
        {
            if (p == IntPtr.Zero) return false;
            if (e.Value < 0)
            {
                if (OrigInt.TryGetValue(key, out int o) && Mem.I(p, off) != o) { Mem.WI(p, off, o); return true; }
                return false;
            }
            if (!OrigInt.ContainsKey(key)) OrigInt[key] = Mem.I(p, off);
            if (Mem.I(p, off) != e.Value) { Mem.WI(p, off, e.Value); return true; }
            return false;
        }

        private static bool WriteCfgByte(ConfigEntry<int> e, IntPtr p, int off, string key)
        {
            if (p == IntPtr.Zero) return false;
            if (e.Value < 0)
            {
                if (OrigInt.TryGetValue(key, out int o) && Mem.B(p, off) != (byte)o) { Mem.WB(p, off, (byte)o); return true; }
                return false;
            }
            if (!OrigInt.ContainsKey(key)) OrigInt[key] = Mem.B(p, off);
            if (Mem.B(p, off) != (byte)e.Value) { Mem.WB(p, off, (byte)e.Value); return true; }
            return false;
        }

        internal static void ApplyUrp()
        {
            try
            {
                var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                if (rp == null) return;
                IntPtr p = GetPtr(rp);
                if (p == IntPtr.Zero) return;

                bool on = CfgEnable.Value;
                string pk = p.ToString("X");

                Mem.WB(p, A_SupportsHDR, (byte)((on && CfgHDR.Value) ? 1 : 0));
                Mem.WI(p, A_MSAA, (on && CfgMSAA.Value) ? 4 : 1);
                Mem.WB(p, A_RequireDepthTexture, (byte)((on && CfgDepth.Value) ? 1 : 0));
                Mem.WB(p, A_RequireOpaqueTexture, (byte)((on && CfgOpaque.Value) ? 1 : 0));

                bool sh = on && CfgShadows.Value;
                Mem.WB(p, A_MainLightShadowsSupported, (byte)(sh ? 1 : 0));
                Mem.WB(p, A_AdditionalLightShadowsSupported, (byte)(sh ? 1 : 0));
                Mem.WB(p, A_SoftShadowsSupported, (byte)(sh ? 1 : 0));
                Mem.WI(p, A_ShadowCascadeCount, sh ? 2 : 1);
                Mem.WI(p, A_MainLightShadowmapResolution, CfgShadowRes.Value);
                Mem.WI(p, A_AdditionalLightsPerObjectLimit, CfgAddLights.Value);
                Mem.WF(p, A_ShadowDistance, (float)CfgShadowDist.Value);

                float rs = (on ? Math.Max(20, Math.Min(200, CfgRenderScale.Value)) : 100) / 100f;
                Mem.WF(p, A_RenderScale, rs);

                // ---- new levers ----
                WriteCfgInt(CfgShEval, p, A_ShEvalMode, "sheval@" + pk);
                WriteCfgInt(CfgMainLightMode, p, A_MainLightRenderingMode, "mainlight@" + pk);
                WriteCfgInt(CfgAddLightMode, p, A_AdditionalLightsRenderingMode, "addmode@" + pk);
                WriteCfgByte(CfgLodFade, p, A_EnableLODCrossFade, "lodfade@" + pk);
                WriteCfgInt(CfgOpaqueDown, p, A_OpaqueDownsampling, "opaquedown@" + pk);
                WriteCfgByte(CfgReflProbe, p, A_ReflectionProbeBlending, "reflblend@" + pk);
                WriteCfgByte(CfgReflProbe, p, A_ReflectionProbeBoxProjection, "reflbox@" + pk);
                WriteCfgByte(CfgCookies, p, A_SupportsLightCookies, "cookies@" + pk);

                IntPtr arrPtr = Mem.P(p, A_RendererDataList);
                if (arrPtr != IntPtr.Zero)
                {
                    int len = Mem.I(arrPtr, 0x18);
                    if (len > 0 && len <= 16)
                    {
                        int total = 0, off = 0;
                        for (int i = 0; i < len; i++)
                        {
                            IntPtr d = Marshal.ReadIntPtr(arrPtr + 0x20 + i * IntPtr.Size);
                            if (d == IntPtr.Zero) continue;
                            string dk = d.ToString("X");

                            bool dirty = false;
                            if (Mem.I(d, D_IntermediateTextureMode) != 0) { Mem.WI(d, D_IntermediateTextureMode, 0); dirty = true; }
                            if (Mem.B(d, D_ShadowTransparentReceive) != 0) { Mem.WB(d, D_ShadowTransparentReceive, 0); dirty = true; }
                            if (Mem.I(d, D_CopyDepthMode) != 0) { Mem.WI(d, D_CopyDepthMode, 0); dirty = true; }

                            dirty |= WriteCfgInt(CfgRendererMode, d, D_RenderingMode, "rendermode@" + dk);

                            // 注意：不要再把 postProcessData 置 null。实测收益 0%，但配合 renderer 重建会让游戏卡死。
                            // 后处理改走相机级 m_RenderPostProcessing（见 ApplyCameraTweaks）。

                            // URP 在创建 renderer 时已把 data 里的值拷走：改完必须置 isInvalidated(0x18) 让 renderer 重建。
                            // 重建很贵，加 2 秒冷却，避免连续切换把游戏拖死。
                            if (dirty) _pendingInvalidate.Add(d);
                            if (_pendingInvalidate.Contains(d))
                            {
                                if ((DateTime.UtcNow - _lastInvalidate).TotalSeconds >= 2.0)
                                {
                                    Mem.WB(d, 0x18, 1);
                                    _lastInvalidate = DateTime.UtcNow;
                                    _pendingInvalidate.Remove(d);
                                    Log.LogInfo("[URP] renderer invalidated @" + dk);
                                }
                                else if (!UrpPatched) Log.LogInfo("[URP] invalidate deferred @" + dk);
                            }

                            IntPtr lst = Mem.P(d, D_RendererFeatures);
                            if (lst == IntPtr.Zero) continue;
                            IntPtr items = Mem.P(lst, 0x10);
                            int size = Mem.I(lst, 0x18);
                            if (items == IntPtr.Zero || size <= 0 || size > 64) continue;
                            total += size;
                            bool wantOn = on && CfgFeatures.Value;
                            for (int k = 0; k < size; k++)
                            {
                                IntPtr f = Marshal.ReadIntPtr(items + 0x20 + k * IntPtr.Size);
                                if (f == IntPtr.Zero) continue;
                                byte act = Mem.B(f, 0x18);
                                byte target = (byte)(wantOn ? 1 : 0);
                                if (act != target) Mem.WB(f, 0x18, target);
                                if (target == 0) off++;
                            }
                        }
                        FeatureCount = total; FeatureOff = off;
                    }
                }

                if (!UrpPatched)
                {
                    UrpPatched = true;
                    Log.LogInfo("[URP] patched " + rp.name + " scale=" + Mem.F(p, A_RenderScale) + " featOff=" + FeatureOff + "/" + FeatureCount);
                    DumpAll("first");
                }
            }
            catch (Exception e) { Log.LogWarning("[URP] " + e.Message); }
        }

        // ====================== dump ======================
        private static void AppendField(StringBuilder sb, IntPtr p, string name, int off, char kind)
        {
            int raw = 0; float f = 0f;
            try
            {
                switch (kind)
                {
                    case 'b': raw = Mem.B(p, off); break;
                    case 'i': raw = Mem.I(p, off); break;
                    case 'f': raw = Mem.I(p, off); f = BitConverter.Int32BitsToSingle(raw); break;
                    case 'p':
                        sb.Append("    ").Append(name.PadRight(30)).Append(" = 0x").Append(Mem.P(p, off).ToString("X")).Append('\n');
                        return;
                }
            }
            catch { }
            sb.Append("    ").Append(name.PadRight(30)).Append(" = ");
            if (kind == 'f') sb.Append(f.ToString("F3", CultureInfo.InvariantCulture)).Append(" (raw 0x").Append(raw.ToString("X8")).Append(')');
            else sb.Append(raw);
            sb.Append("   @0x").Append(off.ToString("X2")).Append('\n');
        }

        internal static void DumpAll(string tag)
        {
            try
            {
                var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                if (rp == null) { Log.LogInfo("[Dump:" + tag + "] pipeline=NULL (uri=" + UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline + ")"); return; }

                IntPtr p = GetPtr(rp);
                var sb = new StringBuilder();
                sb.Append("[Dump:" + tag + "] asset=").Append(rp.name).Append(" ptr=0x").Append(p.ToString("X")).Append('\n');
                AppendField(sb, p, "DefaultRendererIndex", A_DefaultRendererIndex, 'i');
                AppendField(sb, p, "RequireDepthTexture", A_RequireDepthTexture, 'b');
                AppendField(sb, p, "RequireOpaqueTexture", A_RequireOpaqueTexture, 'b');
                AppendField(sb, p, "OpaqueDownsampling", A_OpaqueDownsampling, 'i');
                AppendField(sb, p, "SupportsHDR", A_SupportsHDR, 'b');
                AppendField(sb, p, "HDRColorBufferPrecision", A_HDRPrecision, 'i');
                AppendField(sb, p, "MSAA", A_MSAA, 'i');
                AppendField(sb, p, "RenderScale", A_RenderScale, 'f');
                AppendField(sb, p, "UpscalingFilter", A_UpscalingFilter, 'i');
                AppendField(sb, p, "EnableLODCrossFade", A_EnableLODCrossFade, 'b');
                AppendField(sb, p, "ShEvalMode", A_ShEvalMode, 'i');
                AppendField(sb, p, "MainLightRenderingMode", A_MainLightRenderingMode, 'i');
                AppendField(sb, p, "MainLightShadowsSupported", A_MainLightShadowsSupported, 'b');
                AppendField(sb, p, "MainLightShadowmapResolution", A_MainLightShadowmapResolution, 'i');
                AppendField(sb, p, "AdditionalLightsRenderingMode", A_AdditionalLightsRenderingMode, 'i');
                AppendField(sb, p, "AdditionalLightsPerObjectLimit", A_AdditionalLightsPerObjectLimit, 'i');
                AppendField(sb, p, "AdditionalLightShadowsSupported", A_AdditionalLightShadowsSupported, 'b');
                AppendField(sb, p, "AdditionalLightsShadowmapRes", A_AdditionalLightsShadowmapResolution, 'i');
                AppendField(sb, p, "ReflectionProbeBlending", A_ReflectionProbeBlending, 'b');
                AppendField(sb, p, "ReflectionProbeBoxProjection", A_ReflectionProbeBoxProjection, 'b');
                AppendField(sb, p, "ShadowDistance", A_ShadowDistance, 'f');
                AppendField(sb, p, "ShadowCascadeCount", A_ShadowCascadeCount, 'i');
                AppendField(sb, p, "SoftShadowsSupported", A_SoftShadowsSupported, 'b');
                AppendField(sb, p, "AdditionalLightsCookieRes", A_CookieResolution, 'i');
                AppendField(sb, p, "AdditionalLightsCookieFormat", A_CookieFormat, 'i');
                AppendField(sb, p, "UseSRPBatcher", A_UseSRPBatcher, 'b');
                AppendField(sb, p, "SupportsDynamicBatching", A_SupportsDynamicBatching, 'b');
                AppendField(sb, p, "SupportsLightCookies", A_SupportsLightCookies, 'b');
                AppendField(sb, p, "SupportsLightLayers", A_SupportsLightLayers, 'b');

                IntPtr arrPtr = Mem.P(p, A_RendererDataList);
                int len = arrPtr == IntPtr.Zero ? 0 : Mem.I(arrPtr, 0x18);
                sb.Append("  rendererDataList len=").Append(len).Append('\n');
                for (int i = 0; i < len && i < 16; i++)
                {
                    IntPtr d = Marshal.ReadIntPtr(arrPtr + 0x20 + i * IntPtr.Size);
                    if (d == IntPtr.Zero) continue;
                    sb.Append("    [").Append(i).Append("] data ptr=0x").Append(d.ToString("X")).Append(" class=").Append(ClassName(d)).Append('\n');
                    AppendField(sb, d, "  postProcessData", D_PostProcessData, 'p');
                    AppendField(sb, d, "  OpaqueLayerMask", D_OpaqueLayerMask, 'i');
                    AppendField(sb, d, "  TransparentLayerMask", D_TransparentLayerMask, 'i');
                    AppendField(sb, d, "  ShadowTransparentReceive", D_ShadowTransparentReceive, 'b');
                    AppendField(sb, d, "  RenderingMode", D_RenderingMode, 'i');
                    AppendField(sb, d, "  DepthPrimingMode", D_DepthPrimingMode, 'i');
                    AppendField(sb, d, "  CopyDepthMode", D_CopyDepthMode, 'i');
                    AppendField(sb, d, "  AccurateGbufferNormals", D_AccurateGbufferNormals, 'b');
                    AppendField(sb, d, "  IntermediateTextureMode", D_IntermediateTextureMode, 'i');

                    IntPtr lst = Mem.P(d, D_RendererFeatures);
                    IntPtr items = lst == IntPtr.Zero ? IntPtr.Zero : Mem.P(lst, 0x10);
                    int size = lst == IntPtr.Zero ? 0 : Mem.I(lst, 0x18);
                    sb.Append("      features=").Append(size).Append('\n');
                    if (items != IntPtr.Zero && size > 0 && size <= 64)
                    {
                        for (int k = 0; k < size; k++)
                        {
                            IntPtr f = Marshal.ReadIntPtr(items + 0x20 + k * IntPtr.Size);
                            if (f == IntPtr.Zero) continue;
                            sb.Append("        #").Append(k).Append(' ').Append(ClassName(f))
                              .Append(" active=").Append(Mem.B(f, 0x18))
                              .Append(" ptr=0x").Append(f.ToString("X")).Append('\n');
                        }
                    }
                }

                sb.Append("  cam: ").Append(CamStatus).Append('\n');
                foreach (var line in sb.ToString().Split('\n'))
                    if (line.Length > 0) Log.LogInfo(line);
            }
            catch (Exception e) { Log.LogWarning("[Dump] " + e.GetType().Name + ": " + e.Message); }
        }

        // ====================== camera channel ======================
        private static MethodInfo? ResolveGetCamData()
        {
            if (_getCamData != null) return _getCamData;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = a.GetType("UnityEngine.Rendering.Universal.CameraExtensions", false);
                    if (t == null) continue;
                    var m = t.GetMethod("GetUniversalAdditionalCameraData", BindingFlags.Public | BindingFlags.Static);
                    if (m != null) { _getCamData = m; Log.LogInfo("[Cam] resolved CameraExtensions on " + a.GetName().Name); return m; }
                }
                catch { }
            }
            return null;
        }

        // 每个高风险 il2cpp 调用单独放一个方法：被裁剪时只有这一个方法 JIT 失败，
        // 异常在调用点的 try 里被吃掉，不会连累 Load()（Camera.allCameras 已经这样炸过一次）。
        private static int CamCountApi() { return Camera.allCamerasCount; }
        private static int CamFillApi(Camera[] arr) { return Camera.GetAllCameras(arr); }
        private static Camera CamCurrentApi() { return Camera.current; }
        private static float CamFarApi(Camera c) { return c.farClipPlane; }
        private static void CamFarSetApi(Camera c, float v) { c.farClipPlane = v; }

        private static float CamGetFar(Camera c) { try { return CamFarApi(c); } catch { return -1f; } }
        private static void CamSetFar(Camera c, float v) { try { CamFarSetApi(c, v); } catch { } }
        private static int CamTypeApi(Camera c) { return (int)c.cameraType; }
        private static float CamDepthApi(Camera c) { return c.depth; }
        private static int CamMaskApi(Camera c) { return c.cullingMask; }

        // 同样隔离：Application 的这几个成员也可能被裁剪
        private static bool AppFocusedApi() { return Application.isFocused; }
        internal static bool AppFocused { get { try { return AppFocusedApi(); } catch { return false; } } }

        // VSync 会把手里的帧时间量化到 16.7ms 的整数倍：真机 19fps 会显示成 15fps，
        // 任何没跨过一个 vsync 档的优化都看不见。测量和实战都该关掉。
        private static int VSyncGetApi() { return QualitySettings.vSyncCount; }
        private static void VSyncSetApi(int v) { QualitySettings.vSyncCount = v; }
        internal static int VSyncNow { get { try { return VSyncGetApi(); } catch { return -1; } } }
        internal static void ApplyVSync()
        {
            if (CfgVSync == null || CfgVSync.Value < 0) return;
            try { VSyncSetApi(CfgVSync.Value); } catch { }
        }

        // 实测实机场景帧时间精确落在 33.5ms（30fps）的整数倍，怀疑游戏自己设了帧率上限。
        private static void TfpsSetApi(int v) { Application.targetFrameRate = v; }
        private static int TfpsGetApi() { return Application.targetFrameRate; }
        internal static int TargetFpsNow { get { try { return TfpsGetApi(); } catch { return -999; } } }
        internal static void SetTargetFps(int v) { try { TfpsSetApi(v); } catch { } }

        // 渲染前强制关 vsync：游戏会在每帧把自己的 vSyncCount 写回来，2Hz 压不住
        internal static void ForceNoVSync() { try { VSyncSetApi(0); } catch { } }

        private static Camera[]? CamDiscover(out string how)
        {
            var sb = new StringBuilder();
            how = "";

            if (CamPool.Count > 0)
            {
                sb.Append("hook OK pool=").Append(CamPool.Count).Append(" calls=").Append(UrpCameraHook.Calls);
                how = sb.ToString();
                return CamPool.ToArray();
            }
            if (UrpCameraHook.Last != null)
            {
                sb.Append("hook OK (calls=").Append(UrpCameraHook.Calls).Append(")");
                how = sb.ToString();
                return new[] { UrpCameraHook.Last };
            }
            sb.Append("hook: ").Append(UrpCameraHook.Installed).Append(" calls=").Append(UrpCameraHook.Calls);

            try
            {
                int n = CamCountApi();
                sb.Append("allCamerasCount=").Append(n);
                if (n > 0)
                {
                    var arr = new Camera[n];
                    int got = CamFillApi(arr);
                    sb.Append(" GetAllCameras=").Append(got);
                    if (got > 0) { how = sb.ToString(); return arr; }
                }
            }
            catch (Exception e) { sb.Append("count/fill threw ").Append(e.GetType().Name).Append(": ").Append(e.Message); }

            try
            {
                var c = CamCurrentApi();
                if (c != null) { sb.Append(" | Camera.current OK"); how = sb.ToString(); return new[] { c }; }
                sb.Append(" | Camera.current=null");
            }
            catch (Exception e) { sb.Append(" | Camera.current threw ").Append(e.GetType().Name).Append(": ").Append(e.Message); }

            how = sb.ToString();
            return null;
        }

        internal static void ApplyCameraTweaks()
        {
            if (CfgCamTweaks.Value < 0 && CfgFarClip.Value >= 100 && CfgPostFx.Value < 0 && !_forceProbeOnce) return;
            _forceProbeOnce = false;

            // 把最近捕获的相机并入池子（反射只在 Update 做，渲染线程只做 list.Add）
            try
            {
                for (int i = 0; i < UrpCameraHook.Recent.Count; i++)
                {
                    var cam = UrpCameraHook.Recent[i];
                    if (cam == null) continue;
                    IntPtr lp = GetPtr(cam);
                    if (lp != IntPtr.Zero && CamPoolPtrs.Add(lp) && CamPool.Count < 8) CamPool.Add(cam);
                }
            }
            catch { }

            try
            {
                Camera[]? cams = CamDiscover(out string how);
                CamStatus = how;
                if (cams == null || cams.Length == 0) return;

                var sb = new StringBuilder("[Cam] count=" + cams.Length + "\n");
                foreach (var cam in cams)
                {
                    try
                    {
                        IntPtr cp = GetPtr(cam);
                        int ctype = -1; float cdepth = -1f; int cmask = 0;
                        try { ctype = CamTypeApi(cam); } catch { }
                        try { cdepth = CamDepthApi(cam); } catch { }
                        try { cmask = CamMaskApi(cam); } catch { }
                        sb.Append("  cam ptr=0x").Append(cp.ToString("X")).Append(" class=").Append(ClassName(cp));
                        sb.Append(" type=").Append(ctype).Append(" depth=").Append(cdepth.ToString("F1", CultureInfo.InvariantCulture));
                        sb.Append(" mask=0x").Append(cmask.ToString("X"));
                        sb.Append(" far=").Append(CamGetFar(cam).ToString("F1", CultureInfo.InvariantCulture));
                        sb.Append('\n');

                        float far = CamGetFar(cam);
                        if (far > 0f && CfgFarClip.Value < 100)
                        {
                            if (!OrigFarClip.ContainsKey(cp)) OrigFarClip[cp] = far;
                            float target = OrigFarClip[cp] * (CfgFarClip.Value / 100f);
                            if (Math.Abs(far - target) > 0.01f) CamSetFar(cam, target);
                        }
                        else if (far > 0f && OrigFarClip.TryGetValue(cp, out float o) && Math.Abs(far - o) > 0.01f)
                        {
                            CamSetFar(cam, o);
                        }

                        var m = ResolveGetCamData();
                        if (m == null) { sb.Append("    cameraData: CameraExtensions NOT RESOLVED\n"); continue; }
                        object? data = null;
                        try { data = m.Invoke(null, new object[] { cam }); }
                        catch (Exception e) { sb.Append("    cameraData invoke threw ").Append(e.GetType().Name).Append(": ").Append(e.InnerException?.Message ?? e.Message).Append('\n'); continue; }
                        if (data == null) { sb.Append("    cameraData=null\n"); continue; }

                        IntPtr dp = GetPtr(data);
                        sb.Append("    cameraData ptr=0x").Append(dp.ToString("X")).Append('\n');
                        AppendField(sb, dp, "    renderShadows", C_RenderShadows, 'b');
                        AppendField(sb, dp, "    requiresDepthOption", C_RequiresDepthOption, 'i');
                        AppendField(sb, dp, "    requiresOpaqueOption", C_RequiresOpaqueOption, 'i');
                        AppendField(sb, dp, "    cameraType", C_CameraType, 'i');
                        AppendField(sb, dp, "    renderPostProcessing", C_RenderPostProcessing, 'b');
                        AppendField(sb, dp, "    antialiasing", C_Antialiasing, 'i');
                        AppendField(sb, dp, "    antialiasingQuality", C_AntialiasingQuality, 'i');
                        AppendField(sb, dp, "    requiresDepthTexture", C_RequiresDepthTexture, 'b');
                        AppendField(sb, dp, "    requiresColorTexture", C_RequiresColorTexture, 'b');

                        if (CfgCamTweaks.Value == 0 && dp != IntPtr.Zero)
                        {
                            Mem.WB(dp, C_RenderPostProcessing, 0);
                            Mem.WB(dp, C_RenderShadows, 0);
                            Mem.WI(dp, C_Antialiasing, 0);
                            Mem.WB(dp, C_RequiresDepthTexture, 0);
                            Mem.WB(dp, C_RequiresColorTexture, 0);
                        }

                        // 后处理：只改相机数据位（安全），不再动 rendererData.postProcessData（会卡死）
                        if (CfgPostFx.Value == 0 && dp != IntPtr.Zero) Mem.WB(dp, C_RenderPostProcessing, 0);
                        else if (CfgPostFx.Value == 1 && dp != IntPtr.Zero) Mem.WB(dp, C_RenderPostProcessing, 1);
                    }
                    catch (Exception e) { sb.Append("    cam error ").Append(e.GetType().Name).Append(": ").Append(e.Message).Append('\n'); }
                }

                if (_camTries < 3 || CfgFarClip.Value < 100 || CfgCamTweaks.Value == 0)
                {
                    _camTries++;
                    foreach (var line in sb.ToString().Split('\n'))
                        if (line.Length > 0) Log.LogInfo(line);
                }
            }
            catch (Exception e) { CamStatus = "error " + e.GetType().Name + ": " + e.Message; }
        }

        // ====================== bench ======================
        internal static string StartSweepCmd(string arg)
        {
            var p = arg.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3) return "ERR sweep KEY VAL_A VAL_B [windows] [secs]";
            int win = (p.Length > 3 && int.TryParse(p[3], out int w)) ? w : 6;
            int sec = (p.Length > 4 && int.TryParse(p[4], out int s)) ? s : 6;
            if (Runner == null) return "ERR runner not installed";
            SweepText = "";
            Runner.StartSweep(p[0], p[1], p[2], win, sec);
            Log.LogInfo("[Sweep] start key=" + p[0] + " A=" + p[1] + " B=" + p[2] + " windows=" + win + " x " + sec + "s");
            return "OK sweep " + p[0] + " A=" + p[1] + " B=" + p[2] + " windows=" + win + " secs=" + sec;
        }

        internal static void BenchStart(int seconds)
        {
            if (seconds < 3) seconds = 3;
            if (seconds > 120) seconds = 120;
            BenchText = "";
            Runner?.StartBench(seconds);
            Log.LogInfo("[Bench] start " + seconds + "s");
        }

        internal static void BenchFinish(List<float> samplesMs, int lightSkipped, int unfocused)
        {
            if (samplesMs == null || samplesMs.Count < 10) { BenchText = "ERR no valid frames (" + (samplesMs?.Count ?? 0) + " valid, " + lightSkipped + " light, " + unfocused + " unfocused)"; Log.LogWarning("[Bench] " + BenchText); return; }
            var arr = samplesMs.ToArray();
            Array.Sort(arr);
            float p50 = arr[arr.Length / 2];
            float p95 = arr[(int)(arr.Length * 0.95f) >= arr.Length ? arr.Length - 1 : (int)(arr.Length * 0.95f)];
            float min = arr[arr.Length - 1]; // 最大帧时间 = 最差一帧
            BenchText = string.Format(CultureInfo.InvariantCulture,
                "n={0} p50={1:F1}ms({2:F1}fps) p95={3:F1}ms({4:F1}fps) worst={5:F1}ms light={6} unfocused={7}",
                arr.Length, p50, 1000f / p50, p95, 1000f / p95, min, lightSkipped, unfocused);
            Log.LogInfo("[Bench] " + BenchText + "  [" + Status() + "]");
            try
            {
                string csv = Path.Combine(Paths.BepInExRootPath, "plugins", "bench.csv");
                if (!File.Exists(csv))
                    File.AppendAllText(csv, "time,fps_p50,fps_p95,ms_p50,ms_p95,n,settings\n");
                File.AppendAllText(csv, string.Format(CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd HH:mm:ss},{1:F1},{2:F1},{3:F1},{4:F1},{5},\"{6}\"\n",
                    DateTime.Now, 1000f / p50, 1000f / p95, p50, p95, arr.Length, Status()));
            }
            catch { }
        }
    }

    // ============================ camera hook ============================
    // Camera.allCameras / GetAllCameras 被裁剪（allCamerasCount=2 但无法取出数组），
    // Camera.current 在 Update 里恒为 null。所以钩 URP 真正的内部渲染入口拿相机。
    // 只存一个引用，渲染期不做任何额外工作。
    internal static class UrpCameraHook
    {
        internal static Camera? Last = null;
        internal static int Calls = 0;
        internal static string Installed = "not installed";
        // 每帧 RenderCameraStack 会为每个 base camera 调一次；只留 Last 会永远只剩最后那台（UI 相机）。
        // 这里用固定大小的滚动列表收最近 32 次调用，Update 里再去重并入池。
        internal static readonly List<Camera> Recent = new();

        internal static void Install(HarmonyLib.Harmony h)
        {
            try
            {
                var t = AccessTools.TypeByName("UnityEngine.Rendering.Universal.UniversalRenderPipeline");
                if (t == null) { Installed = "URP type not found"; Plugin.Log?.LogWarning("[Hook] " + Installed); return; }

                // URP 真正逐相机的渲染路径是 RenderCameraStack(context, Camera)；
                // RenderSingleCameraInternal / RenderSingleCamera 是公开入口，游戏并不走（实测 calls=0）。
                // 只钩这个 (context, Camera) 的精确重载，绝不碰带 ref CameraData 的那些。
                MethodInfo? m = AccessTools.Method(t, "RenderCameraStack",
                    new[] { typeof(UnityEngine.Rendering.ScriptableRenderContext), typeof(Camera) });
                if (m == null)
                {
                    m = AccessTools.Method(t, "RenderSingleCameraInternal",
                        new[] { typeof(UnityEngine.Rendering.ScriptableRenderContext), typeof(Camera) });
                }
                if (m == null) { Installed = "no hookable render method found"; Plugin.Log?.LogWarning("[Hook] " + Installed); return; }

                var prefix = new HarmonyMethod(typeof(UrpCameraHook).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic));
                h.Patch(m, prefix: prefix);
                Installed = "patched " + m.Name;
                Plugin.Log?.LogInfo("[Hook] " + Installed);
            }
            catch (Exception e) { Installed = "install threw " + e.GetType().Name + ": " + e.Message; Plugin.Log?.LogWarning("[Hook] " + Installed); }
        }

        // 用 __args 而不是按名字注入参数：不同重载的形参名不一样（baseCamera / camera），
        // 按名字匹配会直接 HarmonyException。目标只有 (context, Camera) 这一个安全重载。
        static void Prefix(object[] __args)
        {
            try
            {
                if (__args == null) return;
                for (int i = 0; i < __args.Length; i++)
                {
                    if (__args[i] is Camera c)
                    {
                        Last = c; Calls++;
                        try { if (Plugin.CfgVSync != null && Plugin.CfgVSync.Value == 0) Plugin.ForceNoVSync(); } catch { }
                        if (Recent.Count >= 32) Recent.RemoveAt(0);
                        Recent.Add(c);
                        return;
                    }
                }
            }
            catch { }
        }
    }

    // ============================ runner ============================
    public class PerfRunner : MonoBehaviour
    {
        internal static float LastFps = 0f;

        private float _accum, _fps, _ms, _logT, _tick, _resTick;
        private int _frames;
        private GUIStyle? _lbl, _lblSh, _btn;
        private static int _pendingAction = 0;
        private static int _guiErrCount = 0;
        private static int _styleLang = -1;
        private Font? _cnFont = null;
        private bool _fontTried = false;

        private readonly List<float> _benchMs = new();
        private float _benchRemain = 0f;
        private bool _benchRunning = false;
        private int _benchSkip = 0;
        private int _benchUnfocused = 0;

        // 自动 A/B 交替采样：窗口 ABAB...，同一段场景漂移对两臂影响相同
        private string _swKey = "", _swA = "", _swB = "";
        private int _swTotal = 0, _swIdx = 0, _swSecs = 6;
        private float _swRemain = 0f;
        private bool _swRunning = false;
        private int _swSkip = 0, _swInvalid = 0, _swUnfocused = 0;
        private readonly List<float> _swAcc = new();
        private readonly List<float> _swMedA = new();
        private readonly List<float> _swMedB = new();

        private bool UseCn
        {
            get
            {
                int mode = Plugin.CfgLanguage.Value;
                if (mode == 1) return true;
                if (mode == 2) return false;
                return _cnFont != null;
            }
        }

        private string T(string cn, string en) { return UseCn ? cn : en; }

        private void TryLoadFont()
        {
            if (_fontTried) return;
            _fontTried = true;
            string[] names = { "Microsoft YaHei", "SimHei", "SimSun", "Noto Sans CJK SC" };
            foreach (var n in names)
            {
                try
                {
                    var f = Font.CreateDynamicFontFromOSFont(n, 16);
                    if (f != null) { _cnFont = f; Plugin.Log?.LogInfo("[Font] loaded " + n); break; }
                }
                catch { }
            }
            if (_cnFont == null) Plugin.Log?.LogWarning("[Font] no CJK font available, English fallback");
            Plugin.Log?.LogInfo("[Font] language mode=" + Plugin.CfgLanguage.Value + " useChinese=" + UseCn);
        }

        private void BuildStyles()
        {
            int lang = UseCn ? 1 : 0;
            if (_styleLang == lang && _lbl != null && _btn != null) return;
            try
            {
                var skin = GUI.skin;
                GUIStyle bl = (skin != null && skin.label != null) ? new GUIStyle(skin.label) : new GUIStyle();
                bl.fontSize = 15;
                bl.fontStyle = FontStyle.Bold;
                if (UseCn && _cnFont != null) bl.font = _cnFont;
                try { bl.normal.textColor = Color.white; } catch { }
                _lbl = bl;
                _lblSh = new GUIStyle(bl);
                try { _lblSh.normal.textColor = Color.black; } catch { }
                GUIStyle bb = (skin != null && skin.button != null) ? new GUIStyle(skin.button) : new GUIStyle(bl);
                bb.fontSize = 13;
                if (UseCn && _cnFont != null) bb.font = _cnFont;
                _btn = bb;
                _styleLang = lang;
                Plugin.Log?.LogInfo("[GUI] styles rebuilt, lang=" + (UseCn ? "zh" : "en"));
            }
            catch (Exception e) { Plugin.Log?.LogError("[GUI] BuildStyles: " + e.GetType().Name + " " + e.Message); }
        }

        internal void StartBench(int seconds)
        {
            _benchMs.Clear();
            _benchSkip = 0;
            _benchUnfocused = 0;
            _benchRemain = seconds;
            _benchRunning = true;
            Plugin.BenchText = "running " + seconds + "s";
        }

        internal void StartSweep(string key, string a, string b, int windows, int secs)
        {
            _swKey = key; _swA = a; _swB = b;
            _swTotal = Math.Max(4, windows); _swIdx = 0; _swSecs = Math.Max(2, secs);
            _swMedA.Clear(); _swMedB.Clear(); _swRunning = true;
            _swSkip = 0; _swInvalid = 0; _swUnfocused = 0;
            BeginSweepWindow();
        }

        private void BeginSweepWindow()
        {
            _swAcc.Clear();
            _swRemain = _swSecs;
            string val = (_swIdx % 2 == 0) ? _swA : _swB;
            try { Plugin.ApplyKeyValue(_swKey, val); } catch { }
        }

        private void TickSweep(float dt)
        {
            float ms = dt * 1000f;
            if (!Plugin.AppFocused) _swUnfocused++;
            if (ms >= 18f) _swAcc.Add(ms); else _swSkip++;
            _swRemain -= dt;
            if (_swRemain > 0f) return;
            if (_swAcc.Count < _swSecs * 4)
            {
                _swInvalid++;                       // 这一段基本不是真实场景，整窗作废
            }
            else
            {
                var arr = _swAcc.ToArray();
                Array.Sort(arr);
                float p50 = arr[arr.Length / 2];
                if (_swIdx % 2 == 0) _swMedA.Add(p50); else _swMedB.Add(p50);
            }
            _swIdx++;
            if (_swIdx < _swTotal) { BeginSweepWindow(); return; }
            _swRunning = false;
            FinishSweep();
        }

        private static float Median(List<float> v)
        {
            if (v.Count == 0) return 0f;
            var a = v.ToArray(); Array.Sort(a);
            return a[a.Length / 2];
        }

        private void FinishSweep()
        {
            float a = Median(_swMedA), b = Median(_swMedB);
            if (a <= 0f || b <= 0f) { Plugin.SweepText = "ERR sweep no valid windows (invalid=" + _swInvalid + " skip=" + _swSkip + " unfocused=" + _swUnfocused + ")"; return; }
            float gain = (a / b - 1f) * 100f;
            string txt = string.Format(CultureInfo.InvariantCulture,
                "{0}: A({1})={2:F1}ms/{3:F1}fps  B({4})={5:F1}ms/{6:F1}fps  => B gains {7:+0.0;-0.0}%  [nA={8} nB={9} invalid={10} skip={11} unfocused={12}]",
                _swKey, _swA, a, 1000f / a, _swB, b, 1000f / b, gain, _swMedA.Count, _swMedB.Count, _swInvalid, _swSkip, _swUnfocused);
            Plugin.SweepText = txt;
            Plugin.Log?.LogInfo("[Sweep] " + txt);
            try
            {
                string csv = Path.Combine(Paths.BepInExRootPath, "plugins", "sweep.csv");
                if (!File.Exists(csv)) File.AppendAllText(csv, "time,key,A,B,fpsA,fpsB,gainPct,nA,nB\n");
                File.AppendAllText(csv, string.Format(CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd HH:mm:ss},{1},{2},{3},{4:F1},{5:F1},{6:F1},{7},{8}\n",
                    DateTime.Now, _swKey, _swA, _swB, 1000f / a, 1000f / b, gain, _swMedA.Count, _swMedB.Count));
            }
            catch { }
            try { Plugin.ApplyKeyValue(_swKey, _swA); } catch { }   // 结束回到基线臂
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            _accum += dt; _frames++;
            if (_accum >= 0.5f)
            {
                _fps = _frames / _accum;
                _ms = _accum * 1000f / _frames;
                LastFps = _fps;
                Plugin.LastFpsVal = _fps;
                _accum = 0; _frames = 0;
                // 游戏会在切场景/应用画质时把 vsync 重新打开，3 秒一次压不住：改成 2Hz
                try { Plugin.ApplyVSync(); } catch { }
            }

            if (_benchRunning)
            {
                float bms = dt * 1000f;
                if (!Plugin.AppFocused) _benchUnfocused++;              // 只记录，不再作废（失焦≠不渲染）
                if (bms >= 18f) _benchMs.Add(bms); else _benchSkip++;    // 标题/主菜单被 vsync 钉在 16.7ms，18ms 门槛正好把它排除
                _benchRemain -= dt;
                if (_benchRemain <= 0f)
                {
                    _benchRunning = false;
                    Plugin.BenchFinish(_benchMs, _benchSkip, _benchUnfocused);
                }
            }

            if (_swRunning) TickSweep(dt);

            _logT += dt;
            if (_logT >= 10f)
            {
                _logT = 0;
                Plugin.Log?.LogInfo("[FPS] " + _fps.ToString("F1") + " (" + _ms.ToString("F1") + "ms) " + Screen.width + "x" + Screen.height + " vs=" + Plugin.VSyncNow + " tfps=" + Plugin.TargetFpsNow + " " + Plugin.Status());
                try { File.AppendAllText(Path.Combine(Paths.BepInExRootPath, "plugins", "perf_fps.log"), $"{DateTime.Now:HH:mm:ss}\t{_fps:F1}\t{_ms:F1}\t{Screen.width}x{Screen.height}\n"); } catch { }
            }

            _tick += dt;
            if (_tick >= 3f) { _tick = 0; try { Plugin.ApplyUrp(); Plugin.ApplyShaderLod(); Plugin.ApplyCameraTweaks(); Plugin.ApplyVSync(); } catch { } }

            _resTick += dt;
            if (_resTick >= 1f) { _resTick = 0; if (Plugin.CfgKeepResolution.Value) { try { Plugin.ApplyResolution(); } catch { } } }

            try { if (Input.GetKeyDown(KeyCode.F8)) Plugin.CfgShowPanel.Value = !Plugin.CfgShowPanel.Value; } catch { }

            if (_pendingAction != 0)
            {
                int a = _pendingAction;
                _pendingAction = 0;
                try { Plugin.DoAction(a); } catch { }
            }
        }

        private void OnGUI()
        {
            try
            {
                if (!Plugin.CfgShowPanel.Value) return;
                TryLoadFont();
                BuildStyles();
                if (_lbl == null || _btn == null) return;

                float x = 10f, y = 10f, lh = 22f, bw = 150f, gap = 5f;
                int r = 0;

                Lbl(x, y, r, lh, T("帧率 ", "FPS ") + _fps.ToString("F1") + "  " + _ms.ToString("F1") + T("毫秒  ", "ms  ") + Screen.width + "x" + Screen.height); r++;

                Bt(x, y, r, lh, bw, T("分辨率 -", "res -"), 16);
                Bt(x + (bw + gap), y, r, lh, bw, ResLabel(), 0);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, T("分辨率 +", "res +"), 17); r++;

                Bt(x, y, r, lh, bw, T("渲染比例 -10", "scale -10"), 1);
                Bt(x + (bw + gap), y, r, lh, bw, T("渲染比例 ", "scale ") + Plugin.CfgRenderScale.Value + "%", 0);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, T("渲染比例 +10", "scale +10"), 2); r++;

                Bt(x, y, r, lh, bw, T("着色器LOD -25", "shaderLOD -25"), 20);
                Bt(x + (bw + gap), y, r, lh, bw, T("LOD ", "LOD ") + Plugin.CfgShaderLod.Value, 0);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, T("着色器LOD +25", "shaderLOD +25"), 21); r++;

                Bt(x, y, r, lh, bw, Plugin.CfgShadows.Value ? T("阴影：开", "Shadows ON") : T("阴影：关", "Shadows OFF"), 7);
                Bt(x + (bw + gap), y, r, lh, bw, Plugin.CfgHDR.Value ? T("HDR：开", "HDR ON") : T("HDR：关", "HDR OFF"), 8);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, Plugin.CfgMSAA.Value ? T("抗锯齿：开", "MSAA ON") : T("抗锯齿：关", "MSAA OFF"), 9); r++;

                Bt(x, y, r, lh, bw, Plugin.CfgFeatures.Value ? T("后处理链：开", "PostFX chain ON") : T("后处理链：关", "PostFX chain OFF"), 12);
                Bt(x + (bw + gap), y, r, lh, bw, PfxLabel(), 30);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, T("渲染模式 ", "Renderer ") + ModeLabel(Plugin.CfgRendererMode.Value, true), 31); r++;

                Bt(x, y, r, lh, bw, T("光照求值 ", "ShEval ") + ModeLabel(Plugin.CfgShEval.Value, false), 32);
                Bt(x + (bw + gap), y, r, lh, bw, T("主光 ", "MainLight ") + ModeLabel(Plugin.CfgMainLightMode.Value, false), 33);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, T("额外光 ", "AddLight ") + ModeLabel(Plugin.CfgAddLightMode.Value, false), 34); r++;

                Bt(x, y, r, lh, bw, Plugin.CfgCamTweaks.Value == 0 ? T("相机微调：开", "CamTweaks ON") : T("相机微调：关", "CamTweaks OFF"), 35);
                Bt(x + (bw + gap), y, r, lh, bw, T("远景 -10", "far -10"), 36);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, T("远景 ", "far ") + Plugin.CfgFarClip.Value + "%", 37); r++;

                Bt(x, y, r, lh, bw, T("基准测试 15s", "bench 15s"), 38);
                Bt(x + (bw + gap), y, r, lh, bw, T("导出资产", "dump asset"), 39);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, Plugin.CfgEnable.Value ? T("总开关：开", "Master ON") : T("总开关：关", "Master OFF"), 14); r++;

                Bt(x, y, r, lh, bw, T("语言：", "Lang: ") + LangLabel(), 22);
                Bt(x + (bw + gap), y, r, lh, bw, T("锁定分辨率：", "KeepRes: ") + (Plugin.CfgKeepResolution.Value ? T("开", "ON") : T("关", "OFF")), 19);
                Bt(x + (bw + gap) * 2, y, r, lh, bw, T("回到原生分辨率", "Native res"), 18); r++;

                Lbl(x, y, r, lh, T("基准结果：", "bench: ") + (Plugin.BenchText.Length == 0 ? T("无", "none") : Plugin.BenchText)); r++;
                Lbl(x, y, r, lh, T("相机：", "cam: ") + Plugin.CamStatus); r++;
                Lbl(x, y, r, lh, T("按 F8 隐藏   管道 FrontierTalePerf", "F8 hide   pipe FrontierTalePerf")); r++;
            }
            catch (Exception e)
            {
                if (_guiErrCount < 10)
                {
                    _guiErrCount++;
                    try { Plugin.Log?.LogError("[GUI] #" + _guiErrCount + ": " + e.GetType().Name + " - " + e.Message); } catch { }
                }
            }
        }

        private string ModeLabel(int v, bool renderer)
        {
            if (v < 0) return T("保持", "keep");
            if (renderer) return v == 0 ? "Forward" : v == 1 ? "Deferred" : "Forward+";
            return v == 0 ? T("关", "off") : v == 1 ? T("顶点", "vertex") : T("像素", "pixel");
        }

        private string PfxLabel()
        {
            int v = Plugin.CfgPostFx.Value;
            if (v < 0) return T("后处理：保持", "PostFX: keep");
            return v == 0 ? T("后处理：关", "PostFX: OFF") : T("后处理：开", "PostFX: ON");
        }

        private string LangLabel()
        {
            int m = Plugin.CfgLanguage.Value;
            if (m == 1) return T("中文", "Chinese");
            if (m == 2) return T("英文", "English");
            return T("自动", "Auto") + (UseCn ? T("(中)", "(zh)") : T("(英)", "(en)"));
        }

        private string ResLabel()
        {
            int i = Math.Max(0, Math.Min(4, Plugin.CfgResolutionIndex.Value));
            string[] labels = { "1366x768", "1024x576", "819x460", "683x384", "640x360" };
            return labels[i];
        }

        private void Lbl(float x, float y, int row, float lh, string s)
        {
            if (_lblSh != null) GUI.Label(new Rect(x + 1.5f, y + row * lh + 1.5f, 1200f, lh), s, _lblSh);
            if (_lbl != null) GUI.Label(new Rect(x, y + row * lh, 1200f, lh), s, _lbl);
        }

        private void Bt(float x, float y, int row, float lh, float w, string s, int action)
        {
            if (action == 0) { GUI.Label(new Rect(x, y + row * lh, w, lh), s, _lbl); return; }
            if (GUI.Button(new Rect(x, y + row * lh, w, lh), s, _btn)) _pendingAction = action;
        }
    }
}

