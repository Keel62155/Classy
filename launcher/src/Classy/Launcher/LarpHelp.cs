// SPDX-License-Identifier: GPL-3.0-or-later
namespace Classy.Launcher;

static class LarpHelp
{
    static readonly Dictionary<string, string> Details = new()
    {
        ["upscaler"] = "DLSS uses NVIDIA reconstruction; FSR uses AMD's cross-vendor path. Off uses the game's render scaling instead. The selected backend must have its runtime libraries installed.",
        ["frame_generator"] = "Select the frame-generation backend independently of the picture upscaler. DLSS on RTX 40 supports native 2×. Higher multipliers require another supported path; selecting a number does not unlock unsupported hardware.",
        ["motion_blur"] = "Enables or disables the game's motion-blur effect. It changes the picture, not the frame-generation multiplier.",
        ["object_detail_distance"] = "Scales how far detailed world objects remain visible. Lower values can reduce scene work, with more noticeable level-of-detail transitions.",
        ["grass_lod"] = "Adjusts vegetation detail distance. Lower values can reduce distant grass detail; this is separate from disabling foliage.",
        ["vehicle_lod_bias"] = "Adjusts the game's choice of vehicle detail levels. Test changes in the same traffic scene; its precise visual and performance effect is not verified by this launcher.",
        ["lighting_quality"] = "Sets the title's general lighting quality level. Higher quality may increase GPU work; the exact pass changes depend on the game.",
        ["global_illumination_quality"] = "Controls the title's indirect-lighting quality: light bounced around the environment. This can affect the appearance and cost of shaded areas.",
        ["particle_quality"] = "Controls particle-effect quality, such as smoke, sparks and similar effects.",
        ["tessellation"] = "Controls additional geometry detail generated for supported surfaces.",
        ["decal_quality"] = "Controls the quality of surface overlays such as marks and stains.",
        ["fur_display_quality"] = "Controls rendering quality for fur-covered surfaces.",
        ["hair_simulation_quality"] = "Controls the title's hair-simulation quality. Its effect depends on the characters visible in the scene.",
        ["hair_gpu_memory_budget"] = "Sets the title's qualitative GPU-memory budget for hair. These levels are not fixed megabyte limits.",
        ["tree_quality"] = "Controls tree rendering detail. This is a quality setting, not an instruction to remove trees.",
        ["tree_tessellation_enabled"] = "Allows extra geometry detail for tree surfaces where supported by the title.",
        ["timecycle_quality"] = "Controls the title's time-of-day lighting and atmosphere quality.",
        ["map_msaa"] = "Requests multisample anti-aliasing for the map. It is separate from DLSS and the main view's temporal anti-aliasing.",
        ["directional_shadow_quality"] = "Controls shadows from directional lights such as the sun.",
        ["local_shadow_quality"] = "Controls shadows from local lights, such as lamps and vehicle lights.",
        ["shadow_alpha_shadow_quality"] = "Controls shadow detail for alpha-masked surfaces, including foliage.",
        ["shadow_grass_shadows"] = "Controls the quality of grass shadows.",
        ["shadow_soft_shadows"] = "Controls filtering of shadow edges, making supported shadows appear softer.",
        ["rt_directional_shadows"] = "Controls the title's requested ray-traced directional-shadow quality. It does not guarantee that the compatibility layer implements every ray-tracing pass.",
        ["rt_local_shadows"] = "Controls the title's requested ray-traced shadows from local lights. Runtime support still determines what can render.",
        ["reflection_quality"] = "Controls the title's general reflection quality. Compare water, glass and reflective surfaces when testing a change.",
        ["mirror_quality"] = "Controls mirror rendering quality. Mirrors can require additional views of the scene.",
        ["reflection_resolution_scale"] = "Scales the resolution used for supported reflection images. Lower values can look softer.",
        ["water_quality"] = "Controls the title's overall water rendering quality.",
        ["water_lighting_quality"] = "Controls lighting calculations for water surfaces.",
        ["water_simulation_quality"] = "Controls the title's water simulation quality.",
        ["water_surface_wave_sim_quality"] = "Controls surface-wave simulation quality. It is separate from the final water lighting.",
        ["water_tessellation_quality"] = "Controls water-surface geometry subdivision and detail.",
        ["volumetrics_quality"] = "Controls volumetric effects such as fog and light shafts.",
        ["volumetrics_lighting_quality"] = "Controls lighting quality inside volumetric fog and similar volumes.",
        ["texture_streaming_quality"] = "Controls the title's texture-streaming quality. This is separate from the launch-time stream-memory budget.",
        ["people_texture_limit"] = "Limits the title's requested texture quality for people.",
        ["people_props_texture_limit"] = "Limits texture quality for props associated with characters.",
        ["vehicle_texture_limit"] = "Limits the title's requested vehicle texture quality.",
        ["weapon_texture_limit"] = "Limits the title's requested weapon texture quality.",
        ["language"] = "Selects the title's language. This does not change the Classy launcher's own language.",
        ["frame_rate"] = "The title's saved frame-rate request. The frame-rate limit in Launch settings overrides it, exactly as Ignition does. Generated frames are not application frames."
    };
    public static string For(LarpSettings.Option option)
    {
        string text = LarpSettings.About.GetValueOrDefault(option.Key, Details.GetValueOrDefault(option.Key, ""));
        if (text.Length == 0 && option.Key.StartsWith("texture_distance_"))
            text = "Sets the title's texture-distance multiplier for " + LarpPresentation.Label(option.Caption).Replace("Texture Distance, ", "").ToLowerInvariant() + ". It affects the title's texture-detail requests; it is not a megabyte memory cap.";
        if (text.Length == 0)
            text = "Sets the title's " + LarpPresentation.Label(option.Caption).ToLowerInvariant() + " option. Its exact rendering effect has not been established by this launcher; leave Default unless you want to test it.";
        if (option.IsQuality) text += "\n\nLow through Ultra request increasing quality; an FPS benefit is not guaranteed.";
        if (option.Section == "untested") text += "\n\nExperimental title setting: upstream has not validated every visual effect. Default preserves the title's own value.";
        return text + "\n\nINI: [" + option.Section + "] " + option.Key;
    }
    public static string Launch(string key) => key switch
    {
        "console" => "Select the emulated console profile. Series S generally requests less detail than Series X. This is independent of output resolution.",
        "frame_rate" => "Application-frame target used at launch, overriding the title's saved cap. This is not the generated/displayed FPS target. 1000 is the highest exposed target, not a guarantee of that rate.",
        "intro" => "Play the opening sequence. Off supplies Ignition's normal skip-intro launch argument.",
        "dlss_preset" => "Choose NVIDIA's DLSS reconstruction model preset. Default leaves the runtime's choice unchanged. These model letters are separate from Performance/Quality input resolution.",
        "fsr_auto_exposure" => "Controls FSR's exposure estimation. Default keeps the runtime's behavior; Off explicitly disables this override path.",
        "smooth_shaders" => "Requests the upstream 8 ms pipeline-wait setting. This can change shader-compilation hitch behavior; it does not improve every workload.",
        "no_mods" => "Requests LarpCity's no-mods mode. It does not remove installed files or guarantee that an external DLL proxy will not load.",
        "controls_mode" => "Automatic follows the active input device. Keyboard & mouse requests native PC input; Controller requests pad input. This is separate from button-prompt appearance.",
        "prompts" => "Choose keyboard/mouse, Xbox or PlayStation button labels. Automatic lets the runtime choose from the available input devices.",
        "mouse_camera" => "Direct mouse uses the native camera path. Emulated stick maps mouse movement onto a controller stick.",
        "ds_triggers" => "Enable DualSense adaptive-trigger effects when supported hardware and libraries are available.",
        "ds_trigger_strength" => "Adjust the intensity of supported DualSense adaptive-trigger effects.",
        "ds_haptics" => "Enable supported DualSense haptic feedback. This does not install missing controller libraries.",
        "ds_lightbar" => "Choose a DualSense lightbar color. Automatic leaves color control to the runtime.",
        _ => "Saved for the next launch. Default preserves the runtime's own behavior."
    };
}
