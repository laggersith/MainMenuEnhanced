using UnityEngine;

namespace MainMenuEnhanced
{
    public class PerformanceOverlay : MonoBehaviour
    {
        private float deltaTime = 0f;
        private GUIStyle style;

        private void Update()
        {
            deltaTime += (Time.unscaledDeltaTime - deltaTime) * 0.1f;
        }

        private void OnGUI()
        {
            if (deltaTime <= 0f)
                return;

            if (style == null)
            {
                style = new GUIStyle();
                style.fontSize = 18;
                style.fontStyle = FontStyle.Bold;
                style.normal.textColor = Color.white;
            }

            float fps = 1f / deltaTime;
            float ms = deltaTime * 1000f;

            GUI.Label(
                new Rect(15, 15, 300, 30),
                $"FPS: {fps:F0} | {ms:F1} ms",
                style
            );
        }
    }
}