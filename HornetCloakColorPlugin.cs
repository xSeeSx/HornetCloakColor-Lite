using System.Collections;
using BepInEx;
using UnityEngine;
using BepInEx.Logging;
using HornetCloakColor.Client;
using HornetCloakColor.Shared;

namespace HornetCloakColor
{
    // Local-only cloak recolor.
    [BepInAutoPlugin(id: "hornet.cloak.color.lite")]
    public partial class HornetCloakColorPlugin : BaseUnityPlugin
    {
        internal static HornetCloakColorPlugin? Instance { get; private set; }
        internal static ManualLogSource? LogSource { get; private set; }
        internal CloakColorConfig ColorConfig { get; private set; } = null!;


        private void Awake()
        {
            Instance = this;
            LogSource = Logger;

            ColorConfig = new CloakColorConfig(Config);
            if (CloakShaderManager.Shader == null || !CloakShaderManager.Shader.isSupported)
            {
                Logger.LogError("Cloak shader missing or unsupported; recolor disabled to preserve original sprites.");
                return;
            }
            CloakPaletteConfig.Load();
            CloakSpritesheetOverlay.EnsureCreated();

            var sweepDelays = CloakPaletteConfig.MissingMaskDumpAllowlistSweepDelaysSec;
            if (sweepDelays != null && sweepDelays.Length > 0)
                StartCoroutine(AllowlistMissingMaskSweepRoutine(sweepDelays));

            // Stand up the scene-wide scanner before the hero loads so orphan Hornet
            // renderers (steam-vent recoil, item-get pose, etc.) get tinted as soon as
            // they appear, even if the hero's hierarchy never owns them.
            CloakSceneScanner.EnsureCreated();

            CloakColorApplier.SetLocalSceneColor(ColorConfig.EffectiveColor);


            // Same-frame tint for newly-spawned tk2dSprites (e.g. Knight Spike Death(Clone)).
            // Without this, transient sprites can spawn-and-despawn between backstop rescans
            // and never get tinted — the visible "sometimes she's tinted, sometimes not" bug.
            CloakSpawnHookHarmonyPatcher.Apply();
            CloakTk2dHarmonyPatcher.Apply();
            CloakMeshRendererEnableHarmonyPatcher.Apply();
            CloakHeroDamageHarmonyPatcher.Apply();

            ColorConfig.ColorChanged += OnConfigColorChanged;

            HeroController.OnHeroInstanceSet += OnHeroInstanceSet;

            Log.Info($"{Name} v{Version} loaded.");
        }

        /// <summary>
        /// Runs <see cref="CloakMaskManager.SweepAllowlistedLoadedTexturesForMissingMaskDumps"/> after each delay so atlases
        /// that load later (menus, scene loads) still get a chance to dump without binding every sprite first.
        /// </summary>
        private IEnumerator AllowlistMissingMaskSweepRoutine(float[] delaysSec)
        {
            foreach (var sec in delaysSec)
            {
                if (sec > 0f)
                    yield return new WaitForSecondsRealtime(sec);

                CloakMaskManager.SweepAllowlistedLoadedTexturesForMissingMaskDumps();
            }
        }

        private void OnHeroInstanceSet(HeroController hero)
        {
            var color = ColorConfig.EffectiveColor;
            CloakColorApplier.Apply(hero.gameObject, color);
            CloakColorApplier.SetLocalSceneColor(color);

        }

        private void OnConfigColorChanged(CloakColor color)
        {
            if (CloakPaletteConfig.DebugLogging)
            {
                Log.Info($"Cloak color changed to {color}");
            }

            if (HeroController.SilentInstance != null)
            {
                CloakColorApplier.Apply(HeroController.SilentInstance.gameObject, color);
            }
            CloakColorApplier.SetLocalSceneColor(color);


        }
    }
}
