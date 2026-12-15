using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.Core
{
    /// <summary>
    /// Locks mobile devices to Landscape orientation, caps FPS to 60, keeps the screen awake,
    /// and ensures on-screen touch controls are attached at runtime.
    /// </summary>
    public static class MobilePerformanceBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyMobileDefaults()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            Screen.orientation = ScreenOrientation.AutoRotation;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureMobileControls()
        {
            if (Object.FindAnyObjectByType<MobileTouchControls>() == null)
            {
                var go = new GameObject("MobileTouchControls");
                Object.DontDestroyOnLoad(go);
                go.AddComponent<MobileTouchControls>();
            }
        }
    }
}
