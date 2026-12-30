using UnityEngine;
using ValheimTTT.Config;

namespace ValheimTTT.UI
{
    /// <summary>
    /// Resolution-aware IMGUI scaling helper (1080p baseline with user multiplier)
    /// for 1440p, 4K, and Steam Deck layouts via <see cref="GUI.matrix"/>.
    /// </summary>
    public static class TttUiScale
    {
        public const float ReferenceHeight = 1080f;
        public const float MinUserScale = 0.75f;
        public const float MaxUserScale = 2.0f;
        public const float MinEffectiveScale = 0.80f;
        public const float MaxEffectiveScale = 2.25f;

        public static float ComputeScale()
        {
            float rawUserScale = TttConfig.Instance?.UiScale?.Value ?? 1.0f;
            float userScale = Mathf.Clamp(rawUserScale, MinUserScale, MaxUserScale);
            return Mathf.Clamp((Screen.height / ReferenceHeight) * userScale, MinEffectiveScale, MaxEffectiveScale);
        }

        public static Matrix4x4 BeginGuiScale(out float virtualWidth, out float virtualHeight, out float scale)
        {
            scale = ComputeScale();
            virtualWidth = Screen.width / scale;
            virtualHeight = Screen.height / scale;

            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            return previousMatrix;
        }

        public static void EndGuiScale(Matrix4x4 previousMatrix)
        {
            GUI.matrix = previousMatrix;
        }
    }
}
