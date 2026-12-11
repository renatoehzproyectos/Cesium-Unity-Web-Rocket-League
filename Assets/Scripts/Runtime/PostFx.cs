using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RocketWorld
{
    /// <summary>Filmic post-processing stack built at runtime: ACES tone mapping, HDR bloom, grading, vignette, lens fringe and camera motion blur.</summary>
    public static class PostFx
    {
        public static void Create(bool lowEnd)
        {
            var go = new GameObject("PostFx");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true; volume.priority = 1f;
            var p = ScriptableObject.CreateInstance<VolumeProfile>();

            var tm = p.Add<Tonemapping>(true);
            tm.mode.Override(TonemappingMode.ACES);

            var bloom = p.Add<Bloom>(true);
            bloom.threshold.Override(1.0f);                  // only HDR highlights bloom: sun glints, headlights, the ball glow, boost flame
            bloom.intensity.Override(lowEnd ? 0.35f : 0.6f);
            bloom.scatter.Override(0.68f);
            bloom.tint.Override(new Color(1f, 0.97f, 0.93f));

            var ca = p.Add<ColorAdjustments>(true);
            ca.postExposure.Override(0.3f);
            ca.contrast.Override(10f);
            ca.saturation.Override(6f);

            var vg = p.Add<Vignette>(true);
            vg.intensity.Override(0.2f);
            vg.smoothness.Override(0.55f);

            if (!lowEnd)
            {
                var ab = p.Add<ChromaticAberration>(true);
                ab.intensity.Override(0.05f);

                var mb = p.Add<MotionBlur>(true);
                mb.mode.Override(MotionBlurMode.CameraOnly);
                mb.quality.Override(MotionBlurQuality.Low);
                mb.intensity.Override(0.2f);
            }
            volume.sharedProfile = p;
        }
    }
}
